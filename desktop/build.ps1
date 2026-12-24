<#
.SYNOPSIS
    Script de compilación y empaquetado portable para FM Hub.

.DESCRIPTION
    Compila la aplicación en .NET 10 (WPF / Windows x64) en modalidad portable (self-contained),
    manteniendo las bibliotecas nativas de WPF junto al ejecutable. Opcionalmente ejecuta los self-tests.

.PARAMETER Configuration
    Configuración de compilación (Release por defecto).

.PARAMETER RunTests
    Ejecuta pruebas del motor y de los controles WPF tras la compilación.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$RunTests,
    [switch]$RunPerformanceTests,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$repoRoot = $PSScriptRoot
$projectPath = Join-Path $repoRoot 'src\FmGraphicsStudio.csproj'
$buildRoot = Join-Path $repoRoot 'build'
$portableDir = if (-not $OutputDirectory) { Join-Path $buildRoot 'portable' }
    elseif ([IO.Path]::IsPathRooted($OutputDirectory)) { [IO.Path]::GetFullPath($OutputDirectory) }
    else { [IO.Path]::GetFullPath((Join-Path $repoRoot $OutputDirectory)) }

if (-not (Test-Path $projectPath)) {
    throw "No se encontró el proyecto en $projectPath"
}

# Aislamiento de variables de entorno para una compilación reproducible
$env:DOTNET_CLI_HOME = Join-Path $buildRoot 'dotnet-home'
$env:NUGET_PACKAGES = Join-Path $buildRoot 'nuget'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:MSBuildEnableWorkloadResolver = 'false'

Write-Host "Compilando FM Hub [$Configuration - win-x64]..." -ForegroundColor Cyan

# Compilación de la aplicación portable
# No usamos --artifacts-path porque dispersa las DLL nativas de WPF fuera de la carpeta de publicación
dotnet publish $projectPath `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:EnableCompressionInSingleFile=true `
    -o $portableDir

if ($LASTEXITCODE -ne 0) {
    throw "La compilación falló con código $LASTEXITCODE."
}

# This is the native suite: include the Python payload built by the main builder.
$suiteRoot = Split-Path $repoRoot
$backendDir = Join-Path $suiteRoot 'dist\TouchlineBackend'
if (-not (Test-Path -LiteralPath (Join-Path $backendDir 'TouchlineBackend.exe'))) {
    throw 'Falta el motor Python. Ejecutá primero tools/build_installer.py desde la raíz de FM Hub.'
}
$backendTarget = Join-Path $portableDir 'analyzer'
New-Item -ItemType Directory -Path $backendTarget -Force | Out-Null
Get-ChildItem -LiteralPath $backendDir -Force | Copy-Item -Destination $backendTarget -Recurse -Force
Copy-Item -LiteralPath (Join-Path $suiteRoot 'web\recursos/fmhub.ico') -Destination (Join-Path $portableDir 'fmhub.ico') -Force

Write-Host "`nAplicación portable generada en:" -ForegroundColor Green
Write-Host "  $portableDir" -ForegroundColor White

$exePath = Join-Path $portableDir 'FMHub.exe'
if (-not (Test-Path $exePath)) {
    throw "No se encontró el ejecutable generado en $exePath"
}

# Validate the native dependencies too: a successful publish alone is not
# enough evidence that an existing output folder contains a complete portable.
foreach ($nativeLibrary in @('D3DCompiler_47_cor3.dll', 'PenImc_cor3.dll', 'PresentationNative_cor3.dll', 'vcruntime140_cor3.dll', 'wpfgfx_cor3.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $portableDir $nativeLibrary))) {
        throw "Portable incompleto: falta $nativeLibrary. Revisá la publicación y conservá todas las DLL junto al ejecutable."
    }
}

if ($RunTests) {
    Write-Host "`nEjecutando pruebas del generador (--self-test)..." -ForegroundColor Cyan
    $testOutputDir = Join-Path $buildRoot ('test-output\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
    New-Item -ItemType Directory -Path $testOutputDir -Force | Out-Null

    # Debido a que el ejecutable es de tipo WinExe, Start-Process -Wait con WorkingDirectory garantiza
    # sincronización y resolución correcta de las DLLs nativas de WPF acompañantes.
    $proc = Start-Process -FilePath $exePath `
        -ArgumentList '--self-test', "`"$testOutputDir`"" `
        -WorkingDirectory $portableDir `
        -PassThru -WindowStyle Hidden
    $proc.PriorityClass = 'BelowNormal'
    $proc.WaitForExit()

    $testExit = $proc.ExitCode
    if ($testExit -ne 0) {
        throw "Las pruebas fallaron con código $testExit."
    }

    $resultsJson = Join-Path $testOutputDir 'test-results.json'
    if (Test-Path $resultsJson) {
        $results = Get-Content $resultsJson -Raw | ConvertFrom-Json
        Write-Host "Pruebas pasadas: $($results.passed) ($($results.tests.Count) pruebas ejecutadas con éxito)." -ForegroundColor Green
    }
    $uiProc = Start-Process -FilePath $exePath -ArgumentList '--ui-self-test', "`"$testOutputDir`"" -WorkingDirectory $portableDir -PassThru -WindowStyle Hidden
    $uiProc.PriorityClass = 'BelowNormal'
    $uiProc.WaitForExit()
    if ($uiProc.ExitCode -ne 0) { throw "Fallaron las pruebas de interfaz. Ver $testOutputDir" }
    $cacheProc = Start-Process -FilePath $exePath -ArgumentList '--cache-self-test', "`"$testOutputDir`"" -WorkingDirectory $portableDir -PassThru -WindowStyle Hidden
    $cacheProc.WaitForExit()
    if ($cacheProc.ExitCode -ne 0) { throw "Fallaron las pruebas de caché. Ver $testOutputDir" }
    Write-Host "Pruebas de caché correctas (11 escenarios)." -ForegroundColor Green
    Write-Host "Pruebas de interfaz WPF correctas. Informes: $testOutputDir" -ForegroundColor Green
}

if ($RunPerformanceTests) {
    $performanceOutputDir = Join-Path $buildRoot ('test-output\performance-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Path $performanceOutputDir -Force | Out-Null
    $perfProc = Start-Process -FilePath $exePath -ArgumentList '--performance-test', "`"$performanceOutputDir`"" -WorkingDirectory $portableDir -PassThru -WindowStyle Hidden
    $perfProc.PriorityClass = 'BelowNormal'
    $perfProc.WaitForExit()
    if ($perfProc.ExitCode -ne 0) { throw "Falló la prueba de XML grande. Ver $performanceOutputDir" }
    $cachePerf = Start-Process -FilePath $exePath -ArgumentList '--cache-benchmark', "`"$performanceOutputDir`"" -WorkingDirectory $portableDir -PassThru -WindowStyle Hidden
    $cachePerf.WaitForExit()
    if ($cachePerf.ExitCode -ne 0) { throw "Falló la medición de caché. Ver $performanceOutputDir" }
    Write-Host "Prueba sintética de 600.000 registros correcta. Informe: $performanceOutputDir" -ForegroundColor Green
}
