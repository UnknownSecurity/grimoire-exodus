[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = ((& $dotnet --list-sdks | Select-Object -Last 1) -replace '\s+\[.*$', '')
$compiler = Join-Path (Split-Path $dotnet -Parent) "sdk\$sdk\Roslyn\bincore\csc.dll"
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
$output = Join-Path $repositoryRoot ".tools\ProcessTunerSmoke-$PID.exe"
[IO.Directory]::CreateDirectory((Split-Path -Parent $output)) | Out-Null
try {
    & $dotnet $compiler /nologo /noconfig /nostdlib /langversion:7.3 /target:exe "/out:$output" `
        "/reference:$(Join-Path $framework 'mscorlib.dll')" "/reference:$(Join-Path $framework 'System.dll')" `
        "/reference:$(Join-Path $framework 'System.Core.dll')" `
        (Join-Path $repositoryRoot 'app\Grimoire.Utils\ApplicationProcessTuner.cs') (Join-Path $PSScriptRoot 'ProcessTunerSmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Process tuner test compilation failed.' }
    & $output
    if ($LASTEXITCODE -ne 0) { throw 'Process tuner smoke test failed.' }
}
finally { if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Force } }
