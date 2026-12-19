param(
    [switch]$Execute
)

$ErrorActionPreference = 'Stop'

# Purges dead historical blobs identified in the December 2026 repository audit.
# Dry-run by default. Pass -Execute ONLY after installing git-filter-repo
# and creating a fresh backup/mirror of the repository.

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$targets = @(
    'docs/Relevamiento-FM26-2026-10-25.zip',
    'fm_app/data/models/ocr/PP-OCRv6_rec_small.onnx',
    'fm_app/data/models/ocr/PP-OCRv6_det_small.onnx',
    'desktop/docs/tutoriales/GRÁFICOS POR ENLACE SIMBÓLICO FM.mp4'
)

Write-Host "Repositorio: $repoRoot" -ForegroundColor Cyan
Write-Host "Rutas históricas a eliminar del historial Git:" -ForegroundColor Yellow
$targets | ForEach-Object { Write-Host "  - $_" }

$filterRepo = Get-Command git-filter-repo -ErrorAction SilentlyContinue
if (-not $filterRepo) {
    Write-Host "`n[INFO] git-filter-repo no está instalado." -ForegroundColor Yellow
    Write-Host "Instalalo con:  python -m pip install git-filter-repo"
    if ($Execute) {
        throw "No se puede ejecutar sin git-filter-repo."
    }
    exit 0
}

$argsList = @('--invert-paths', '--force')
foreach ($t in $targets) {
    $argsList += @('--path', $t)
}

if (-not $Execute) {
    Write-Host "`n[DRY-RUN] Comando que se ejecutaría:" -ForegroundColor Green
    Write-Host ("  git filter-repo " + ($argsList -join ' '))
    Write-Host "`nLuego deberías revisar el repo y ejecutar manualmente:" -ForegroundColor Cyan
    Write-Host "  git remote add origin https://github.com/Fede1771/FM-Hub"
    Write-Host "  git push --force --all"
    Write-Host "  git push --force --tags"
    Write-Host "`nPara ejecutar la limpieza local, corré:  .\tools\clean-git-history.ps1 -Execute"
    exit 0
}

Push-Location -LiteralPath $repoRoot
try {
    & git filter-repo @argsList
    if ($LASTEXITCODE -ne 0) {
        throw "git filter-repo devolvió código $LASTEXITCODE"
    }
    & git reflog expire --expire=now --all
    & git gc --prune=now --aggressive
    Write-Host "`nLimpieza local completada. Verificá los commits y luego subí con:" -ForegroundColor Green
    Write-Host "  git remote add origin https://github.com/Fede1771/FM-Hub"
    Write-Host "  git push --force --all"
    Write-Host "  git push --force --tags"
}
finally {
    Pop-Location
}
