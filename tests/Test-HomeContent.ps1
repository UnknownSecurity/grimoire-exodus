[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$OutputDirectory,
    [switch]$Live
)
$ErrorActionPreference = 'Stop'
$rootDirectory = Split-Path -Parent $PSScriptRoot
$testOutput = if ($OutputDirectory) { [IO.Path]::GetFullPath((Join-Path $rootDirectory $OutputDirectory)) } else { Join-Path $rootDirectory "app\bin\$Configuration" }
$client = Join-Path $testOutput 'Grimoire Exodus.exe'
$alias = Join-Path $testOutput 'Grimoire.dll'
$smoke = Join-Path $testOutput "HomeContentSmoke-$PID.exe"
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (Test-Path -LiteralPath $alias) { throw 'The assembly probe already exists.' }
Copy-Item -LiteralPath $client -Destination $alias
try {
    & $compiler /nologo /target:exe /platform:x86 /langversion:5 /reference:System.Net.Http.dll "/reference:$client" "/reference:$(Join-Path $testOutput 'Newtonsoft.Json.dll')" "/out:$smoke" (Join-Path $PSScriptRoot 'HomeContentSmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Home content smoke compilation failed.' }
    Copy-Item -LiteralPath "$client.config" -Destination "$smoke.config"
    $arguments = @()
    if ($Live) { $arguments += '--live' }
    & $smoke @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Home content smoke failed.' }
}
finally {
    foreach ($temporary in @($alias, $smoke, "$smoke.config")) {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}
