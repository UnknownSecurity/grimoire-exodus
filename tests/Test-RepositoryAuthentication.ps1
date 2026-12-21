[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$targetDirectory = if ($OutputDirectory) { [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $repoRoot $OutputDirectory })) } else { Join-Path $repoRoot "app/bin/$Configuration" }
$clientPath = Join-Path $targetDirectory 'Grimoire Exodus.exe'
$jsonPath = Join-Path $targetDirectory 'Newtonsoft.Json.dll'
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$smokePath = Join-Path $targetDirectory 'RepositoryAuthenticationSmoke.exe'
foreach ($required in @($clientPath, $jsonPath, $compilerPath)) { if (!(Test-Path -LiteralPath $required)) { throw 'Build the requested configuration before running this smoke test.' } }
& $compilerPath /nologo /target:exe "/out:$smokePath" "/reference:$clientPath" "/reference:$jsonPath" (Join-Path $PSScriptRoot 'RepositoryAuthenticationSmoke.cs')
if ($LASTEXITCODE -ne 0) { throw 'Repository authentication smoke compilation failed.' }
# Keep an owned probe beside the test executable; no application process is launched.
$probePath = Join-Path $targetDirectory 'Grimoire.dll'
if (Test-Path -LiteralPath $probePath) { throw 'The smoke test will not overwrite an existing assembly probe.' }
try {
    Copy-Item -LiteralPath $clientPath -Destination $probePath
    & $smokePath
    if ($LASTEXITCODE -ne 0) { throw 'Repository authentication smoke failed.' }
} finally { Remove-Item -LiteralPath $probePath -ErrorAction SilentlyContinue }
