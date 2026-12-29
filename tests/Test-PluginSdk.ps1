[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")][string]$Configuration = "Debug",
    [string]$OutputDirectory
)
$ErrorActionPreference = "Stop"
$rootDirectory = Split-Path -Parent $PSScriptRoot
$testOutput = if ($OutputDirectory) { [IO.Path]::GetFullPath((Join-Path $rootDirectory $OutputDirectory)) } else { Join-Path $rootDirectory "app\bin\$Configuration" }
$client = Join-Path $testOutput 'Grimoire Exodus.exe'
$alias = Join-Path $testOutput 'Grimoire.dll'
$smoke = Join-Path $testOutput "PluginSdkSmoke-$PID.exe"
$scratch = Join-Path $testOutput ("PluginSdkData-" + [Guid]::NewGuid().ToString('N'))
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (Test-Path -LiteralPath $alias) { throw 'The assembly probe already exists.' }
Copy-Item -LiteralPath $client -Destination $alias
try {
    $references = @($client, 'DarkUI.dll', 'Grimoire.PluginSdk.dll', 'Grimoire.PluginRuntime.dll', 'Newtonsoft.Json.dll', 'AxInterop.ShockwaveFlashObjects.dll', 'Interop.ShockwaveFlashObjects.dll') | ForEach-Object {
        if ([IO.Path]::IsPathRooted($_)) { "/reference:$_" } else { "/reference:$(Join-Path $testOutput $_)" }
    }
    & $compiler /nologo /target:exe /platform:x86 /langversion:5 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll $references "/out:$smoke" (Join-Path $PSScriptRoot 'PluginSdkSmoke.cs') (Join-Path $PSScriptRoot 'PluginGameplaySmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'SDK smoke compilation failed.' }
    Copy-Item -LiteralPath "$client.config" -Destination "$smoke.config"
    & $smoke $scratch
    if ($LASTEXITCODE -ne 0) { throw 'SDK smoke failed.' }
}
finally {
    foreach ($temporary in @($alias, $smoke, "$smoke.config")) {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
    $resolvedScratch = [IO.Path]::GetFullPath($scratch)
    $expectedParent = [IO.Path]::GetFullPath($testOutput).TrimEnd('\') + '\'
    if (-not $resolvedScratch.StartsWith($expectedParent, [StringComparison]::OrdinalIgnoreCase)) { throw 'Refusing cleanup outside test output.' }
    if (Test-Path -LiteralPath $resolvedScratch) { Remove-Item -LiteralPath $resolvedScratch -Recurse -Force }
}
