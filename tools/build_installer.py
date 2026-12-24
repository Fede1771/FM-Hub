"""FM Hub: Windows packaging and installer builder.
Builds the FM Hub executable and packages it into a native Windows Installer (.msi).
"""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import uuid
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
NAMESPACE = uuid.UUID('4e565251-5443-4c4e-8765-202610260001')


def find_wix():
    configured = os.environ.get('WIX_EXE')
    if configured and Path(configured).is_file():
        return configured
    local = ROOT / '.tmp/wix4/wix.exe'
    if local.exists():
        return str(local)
    wix_exe = Path(os.environ.get('USERPROFILE', '')) / '.dotnet/tools/wix.exe'
    if wix_exe.exists():
        return str(wix_exe)
    wix_which = shutil.which('wix')
    if wix_which:
        return wix_which
    raise FileNotFoundError("No se encontró el ejecutable de WiX (wix.exe). Ejecutá: dotnet tool install --global wix")


def build_pyinstaller():
    print("=== PASO 1: Compilando el motor del Analizador con PyInstaller ===")
    dist_touchline = ROOT / 'dist' / 'TouchlineBackend'
    
    python_exe = sys.executable
    cmd = [
        python_exe, '-m', 'PyInstaller',
        '--noconfirm',
        '--onedir',
        '--windowed',
        '--exclude-module', 'pyinstrument',
        '--exclude-module', 'webview',
        '--exclude-module', 'pythonnet',
        '--exclude-module', 'clr_loader',
        '--name', 'TouchlineBackend',
        '--icon', str(ROOT / 'web/recursos/fmhub.ico'),
        '--add-data', f"{ROOT / 'web'};web",
        '--add-data', f"{ROOT / 'fm_app/data'};fm_app/data",
        '--collect-all', 'fmsave',
        '--collect-all', 'ortools',
        '--collect-all', 'onnxruntime',
        '--collect-all', 'cv2',
        str(ROOT / 'app_desktop.py')
    ]
    print(f"Ejecutando: {' '.join(cmd)}")
    subprocess.run(cmd, cwd=str(ROOT), check=True)
    
    # Ensure touchline.ico is also directly in Touchline folder for shortcuts
    print("Compilación de PyInstaller completada con éxito.")


def build_native():
    """Publish the native host and retain the independent Python engine as payload."""
    output = ROOT / 'dist' / 'FMHub'
    env = {**os.environ, 'DOTNET_CLI_HOME': str(ROOT / 'build/dotnet-home'),
           'NUGET_PACKAGES': str(ROOT / 'build/nuget'), 'DOTNET_CLI_TELEMETRY_OPTOUT': '1',
           'DOTNET_GENERATE_ASPNET_CERTIFICATE': 'false'}
    subprocess.run(['dotnet', 'publish', str(ROOT / 'desktop/src/FmGraphicsStudio.csproj'),
                    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
                    '-p:PublishSingleFile=false', '-p:PublishReadyToRun=true', '-o', str(output)], cwd=ROOT, env=env, check=True)
    subprocess.run(['dotnet','publish',str(ROOT/'scanner/FMHub.Scanner.csproj'),'-c','Release','-r','win-x64','--self-contained','true','-p:PublishReadyToRun=true','-o',str(output/'scanner')],cwd=ROOT,env=env,check=True)
    shutil.copytree(ROOT / 'dist/TouchlineBackend', output / 'analyzer', dirs_exist_ok=True)
    shutil.copy2(ROOT / 'web/recursos/fmhub.ico', output / 'fmhub.ico')
    legal = output / 'Legal'
    legal.mkdir(exist_ok=True)
    for source in (ROOT / 'desktop/docs/Legal').glob('*'):
        if source.is_file():
            shutil.copy2(source, legal / source.name)
    bootstrapper = output / 'MicrosoftEdgeWebview2Setup.exe'
    if not bootstrapper.is_file():
        urllib.request.urlretrieve('https://go.microsoft.com/fwlink/p/?LinkId=2124703', bootstrapper)
    # Do not execute a downloaded prerequisite unless it has Microsoft's signature.
    verification = subprocess.run([shutil.which('pwsh') or 'powershell', '-NoProfile', '-Command',
        '$signature = Get-AuthenticodeSignature -LiteralPath $env:TOUCHLINE_WEBVIEW_SETUP; '
        'if ($signature.Status -ne "Valid" -or $signature.SignerCertificate.Subject -notlike "*Microsoft Corporation*") { exit 1 }'],
        env={**os.environ, 'TOUCHLINE_WEBVIEW_SETUP': str(bootstrapper)}, capture_output=True, text=True)
    if verification.returncode:
        raise RuntimeError('El instalador WebView2 no tiene una firma válida de Microsoft. ' + verification.stderr)
    return output


def generate_wix_source(dist_dir: Path, out_wxs: Path, icon_path: Path, license_path: Path, version='1.8.0'):
    print("=== PASO 2: Generando archivo fuente de WiX (.wxs) ===")
    dist_dir = dist_dir.resolve()
    
    dir_ids = {'': 'INSTALLFOLDER'}
    dir_counter = 0
    
    dirs = []
    files = []
    for root, dirnames, filenames in os.walk(dist_dir):
        rel_root = os.path.relpath(root, dist_dir)
        if rel_root == '.':
            rel_root = ''
        
        for d in sorted(dirnames):
            rel_d = os.path.normpath(os.path.join(rel_root, d)) if rel_root else d
            dir_counter += 1
            d_id = f"Dir_{dir_counter}"
            dir_ids[rel_d] = d_id
            dirs.append((rel_root, d, rel_d, d_id))
            
        for f in sorted(filenames):
            rel_f = os.path.normpath(os.path.join(rel_root, f)) if rel_root else f
            full_f = os.path.join(root, f)
            files.append((rel_root, f, rel_f, full_f))

    children = {}
    for parent_rel, d, rel_d, d_id in dirs:
        children.setdefault(parent_rel, []).append((d, rel_d, d_id))

    def render_dirs(parent_rel, indent=10):
        xml = []
        for d, rel_d, d_id in children.get(parent_rel, []):
            spaces = ' ' * indent
            xml.append(f'{spaces}<Directory Id="{d_id}" Name="{d}">')
            xml.extend(render_dirs(rel_d, indent + 2))
            xml.append(f'{spaces}</Directory>')
        return xml

    dir_hierarchy_xml = '\n'.join(render_dirs(''))

    components_xml = []
    feature_refs = ['<ComponentRef Id="C_Shortcuts" />']
    
    file_counter = 0
    for parent_rel, filename, rel_f, full_f in files:
        file_counter += 1
        target_dir_id = dir_ids[parent_rel]
        comp_guid = str(uuid.uuid5(NAMESPACE, 'comp:win-x64:' + rel_f.lower()))
        
        if rel_f.lower() == 'fmhub.exe':
            file_id = 'TouchlineExe'
            comp_id = 'C_TouchlineExe'
        elif rel_f.lower() == 'microsoftedgewebview2setup.exe':
            file_id = 'WebViewSetup'
            comp_id = 'C_WebViewSetup'
        else:
            file_id = f'F_{file_counter}'
            comp_id = f'C_{file_counter}'
            
        feature_refs.append(f'<ComponentRef Id="{comp_id}" />')
        abs_source = full_f.replace('\\', '/')
        
        components_xml.append(f'''    <Component Id="{comp_id}" Directory="{target_dir_id}" Guid="{comp_guid}">
      <File Id="{file_id}" Source="{abs_source}" KeyPath="yes" />
    </Component>''')

    posix_icon = str(icon_path.resolve()).replace('\\', '/')
    posix_license = str(license_path.resolve()).replace('\\', '/')

    wxs_content = f"""<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs" xmlns:ui="http://wixtoolset.org/schemas/v4/wxs/ui">
  <Package Name="FM Hub · Analizador FM y Config FM"
           Manufacturer="FM Hub"
           Version="{version}"
           UpgradeCode="4E565251-5443-4C4E-8765-202610260001"
           Scope="perUser">
    <MajorUpgrade AllowSameVersionUpgrades="yes" DowngradeErrorMessage="Ya hay una versión más reciente de FM Hub instalada." />
    <MediaTemplate EmbedCab="yes" />
    <WixVariable Id="WixUILicenseRtf" Value="{posix_license}" />

    <Icon Id="AppIcon.ico" SourceFile="{posix_icon}" />
    <Property Id="ARPPRODUCTICON" Value="AppIcon.ico" />
    <Property Id="ARPHELPLINK" Value="https://github.com/Fede1771/FM-Hub" />
    <Property Id="WEBVIEW_USER">
      <RegistrySearch Id="WebViewUser" Root="HKCU" Key="Software\\Microsoft\\EdgeUpdate\\Clients\\{{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}}" Name="pv" Type="raw" Bitness="always32" />
    </Property>
    <Property Id="WEBVIEW_MACHINE">
      <RegistrySearch Id="WebViewMachine" Root="HKLM" Key="Software\\Microsoft\\EdgeUpdate\\Clients\\{{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}}" Name="pv" Type="raw" Bitness="always32" />
    </Property>
    <CustomAction Id="InstallWebView" FileRef="WebViewSetup" ExeCommand="/silent /install" Execute="deferred" Impersonate="yes" Return="check" />
    <InstallExecuteSequence>
      <Custom Action="InstallWebView" After="InstallFiles" Condition="NOT REMOVE AND (NOT WEBVIEW_USER OR WEBVIEW_USER = &quot;0.0.0.0&quot;) AND (NOT WEBVIEW_MACHINE OR WEBVIEW_MACHINE = &quot;0.0.0.0&quot;)" />
    </InstallExecuteSequence>

    <StandardDirectory Id="LocalAppDataFolder">
      <Directory Id="ProgramsFolder" Name="Programs">
        <Directory Id="INSTALLFOLDER" Name="FM Hub">
{dir_hierarchy_xml}
        </Directory>
      </Directory>
    </StandardDirectory>

    <StandardDirectory Id="ProgramMenuFolder">
      <Directory Id="AppProgramMenuFolder" Name="FM Hub" />
    </StandardDirectory>

    <StandardDirectory Id="DesktopFolder" />

    <Component Id="C_Shortcuts" Directory="INSTALLFOLDER" Guid="6E565251-5443-4C4E-8765-202610260002">
      <Shortcut Id="DesktopShortcut"
                Directory="DesktopFolder"
                Name="FM Hub"
                Target="[!TouchlineExe]"
                WorkingDirectory="INSTALLFOLDER"
                Icon="AppIcon.ico">
        <ShortcutProperty Key="System.AppUserModel.ID" Value="FMHub.Desktop" />
      </Shortcut>
      <Shortcut Id="StartMenuShortcut"
                Directory="AppProgramMenuFolder"
                Name="FM Hub"
                Target="[!TouchlineExe]"
                WorkingDirectory="INSTALLFOLDER"
                Icon="AppIcon.ico">
        <ShortcutProperty Key="System.AppUserModel.ID" Value="FMHub.Desktop" />
      </Shortcut>
      <RemoveFolder Id="CleanAppProgramMenuFolder" Directory="AppProgramMenuFolder" On="uninstall" />
      <RegistryValue Root="HKCU" Key="Software\\Touchline\\Install" Name="Installed" Type="integer" Value="1" KeyPath="yes" />
    </Component>

{chr(10).join(components_xml)}

    <Feature Id="MainFeature" Title="FM Hub · Analizador FM y Config FM" Level="1">
      {chr(10).join('      ' + r for r in feature_refs)}
    </Feature>

    <ui:WixUI Id="WixUI_InstallDir" InstallDirectory="INSTALLFOLDER" />
  </Package>
</Wix>"""

    out_wxs.parent.mkdir(parents=True, exist_ok=True)
    out_wxs.write_text(wxs_content, encoding='utf-8')
    print(f"Generado {out_wxs} con {len(files)} archivos y {len(dirs)} carpetas.")


def build_msi(wxs_file: Path, msi_output: Path):
    print("=== PASO 3: Compilando instalador .MSI con WiX ===")
    wix_cmd = find_wix()
    cmd = [
        wix_cmd, 'build',
        str(wxs_file),
        '-arch', 'x64',
        '-ext', 'WixToolset.UI.wixext',
        '-o', str(msi_output)
    ]
    print(f"Ejecutando: {' '.join(cmd)}")
    subprocess.run(cmd, check=True)
    print(f"¡Instalador MSI generado con éxito!\nDestino: {msi_output}\nTamaño: {msi_output.stat().st_size / (1024*1024):.2f} MB")


def main():
    parser = argparse.ArgumentParser(description="FM Hub: compilación e instalador único")
    parser.add_argument('--skip-pyinstaller', action='store_true', help="Omitir el paso de PyInstaller si dist/Touchline ya existe")
    parser.add_argument('--skip-native', action='store_true', help='Usar la ventana nativa ya publicada.')
    parser.add_argument('--version', default='1.8.1', help='Versión MSI (mayor.menor.revisión)')
    args = parser.parse_args()
    if len(args.version.split('.')) != 3 or not all(p.isdigit() and 0 <= int(p) <= 65535 for p in args.version.split('.')):
        parser.error('La versión debe tener tres números entre 0 y 65535.')

    dist_dir = ROOT / 'dist' / 'FMHub'
    if not args.skip_pyinstaller or not (ROOT / 'dist/TouchlineBackend/TouchlineBackend.exe').exists():
        build_pyinstaller()
    else:
        print("Omitiendo PyInstaller (usando dist/Touchline existente).")
    if not args.skip_native or not (dist_dir / 'FMHub.exe').exists():
        build_native()

    wxs_path = ROOT / 'dist' / 'FMHub.wxs'
    icon_path = ROOT / 'web' / 'recursos' / 'fmhub.ico'
    license_path = ROOT / 'tools' / 'license.rtf'
    msi_path = ROOT / 'dist' / 'FMHub-Setup.msi'

    generate_wix_source(dist_dir, wxs_path, icon_path, license_path, args.version)
    build_msi(wxs_path, msi_path)


if __name__ == '__main__':
    main()
