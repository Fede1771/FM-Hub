$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    npm.cmd run review:quality
    if ($LASTEXITCODE -ne 0) { throw "Falló la revisión ($LASTEXITCODE)." }
} finally {
    Pop-Location
}
