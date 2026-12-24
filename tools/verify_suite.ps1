[CmdletBinding()]
param([string]$Executable, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$appRoot = Split-Path $PSScriptRoot
if (-not $Executable) { $Executable = Join-Path $appRoot 'dist\FMHub\FMHub.exe' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $appRoot ('build\verification\suite-packaged-test-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$previousData = $env:TOUCHLINE_DATA_DIR
$previousTest = $env:TOUCHLINE_SUITE_TEST
try {
    $env:TOUCHLINE_DATA_DIR = Join-Path $OutputDirectory 'data'
    $env:TOUCHLINE_SUITE_TEST = '1'
    $test = Start-Process -FilePath $Executable -ArgumentList '--suite-self-test', ('"' + $OutputDirectory + '"') -PassThru -WindowStyle Hidden
    $test.WaitForExit()
    if ($test.ExitCode -ne 0) { throw "Falló la suite: $OutputDirectory" }
    Get-Content -LiteralPath (Join-Path $OutputDirectory 'suite-test-results.json')
}
finally { $env:TOUCHLINE_DATA_DIR = $previousData; $env:TOUCHLINE_SUITE_TEST = $previousTest }
