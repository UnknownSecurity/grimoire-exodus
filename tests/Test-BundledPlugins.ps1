[CmdletBinding()]
param(
    [string]$OutputDirectory = 'installer/obj/build',
    [string]$PluginDirectory = 'installer/obj/stage/OfficialPlugins'
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$output = [IO.Path]::GetFullPath((Join-Path $repository $OutputDirectory))
$plugins = [IO.Path]::GetFullPath((Join-Path $repository $PluginDirectory))
$client = Join-Path $output 'Grimoire Exodus.exe'
$alias = Join-Path $output 'Grimoire.dll'
$smoke = Join-Path $output "BundledPluginsSmoke-$PID.exe"
if (Test-Path -LiteralPath $alias) { throw 'The assembly probe already exists.' }
Copy-Item -LiteralPath $client -Destination $alias
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
    & $compiler /nologo /target:exe /platform:x86 /langversion:5 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/reference:$client" "/reference:$output/DarkUI.dll" "/reference:$output/Grimoire.PluginSdk.dll" "/out:$smoke" (Join-Path $PSScriptRoot 'BundledPluginsSmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Bundled plugin smoke compilation failed.' }
    Copy-Item -LiteralPath "$client.config" -Destination "$smoke.config"
    & $smoke (Join-Path $plugins 'Grimoire.Official.ControlCenter.dll') (Join-Path $plugins 'Grimoire.Official.Mcp.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Bundled plugin smoke failed.' }
}
finally {
    foreach ($temporary in @($alias, $smoke, "$smoke.config")) {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}
