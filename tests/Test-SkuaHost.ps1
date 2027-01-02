[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")][string]$Configuration = "Debug",
    [string]$OutputDirectory
)
$ErrorActionPreference = "Stop"
$rootDirectory = Split-Path -Parent $PSScriptRoot
$testOutput = if ($OutputDirectory) { [IO.Path]::GetFullPath((Join-Path $rootDirectory $OutputDirectory)) } else { Join-Path $rootDirectory "app\bin\$Configuration" }
$client = Join-Path $testOutput 'Grimoire.exe'
if (-not (Test-Path -LiteralPath $client)) {
    $branded = Join-Path $testOutput 'Grimoire Exodus.exe'
    if (Test-Path -LiteralPath $branded) { $client = $branded } else { throw "Grimoire.exe bulunamadi: $testOutput" }
}
$smoke = Join-Path $testOutput ("SkuaHostSmoke-" + $PID + ".exe")
$legacyClient = Join-Path $testOutput 'Grimoire.exe'
$createdLegacyClient = $false
if (-not (Test-Path -LiteralPath $legacyClient)) {
    # Official builds rename Grimoire.exe to "Grimoire Exodus.exe"; the CLR still probes for the
    # assembly name "Grimoire", so provide a temporary copy for the smoke run.
    Copy-Item -LiteralPath $client -Destination $legacyClient
    $createdLegacyClient = $true
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
try {
    $references = @($client, 'Grimoire.SkuaCompat.dll', 'Grimoire.SkuaScripting.dll', 'Newtonsoft.Json.dll') | ForEach-Object {
        if ([IO.Path]::IsPathRooted($_)) { "/reference:$_" } else { "/reference:$(Join-Path $testOutput $_)" }
    }
    & $compiler /nologo /target:exe /platform:x86 /langversion:5 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll $references "/out:$smoke" (Join-Path $PSScriptRoot 'SkuaHostSmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Skua host smoke compilation failed.' }
    Copy-Item -LiteralPath "$client.config" -Destination "$smoke.config"
    & $smoke
    if ($LASTEXITCODE -ne 0) { throw 'Skua host smoke failed.' }
}
finally {
    $temporaryFiles = @($smoke, "$smoke.config")
    if ($createdLegacyClient) { $temporaryFiles += $legacyClient }
    foreach ($temporary in $temporaryFiles) {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}
