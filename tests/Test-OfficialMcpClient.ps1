[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$OutputDirectory,
    [string]$PluginPath
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$testOutput = if ($OutputDirectory) { [IO.Path]::GetFullPath((Join-Path $repository $OutputDirectory)) } else { Join-Path $repository "app\bin\$Configuration" }
$client = Join-Path $testOutput 'Grimoire Exodus.exe'
$alias = Join-Path $testOutput 'Grimoire.dll'
$hostExecutable = Join-Path $testOutput "OfficialMcpClientHost-$PID.exe"
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (Test-Path -LiteralPath $alias) { throw 'The assembly probe already exists.' }
Push-Location (Join-Path $PSScriptRoot 'mcp-client')
try {
    & npm ci --ignore-scripts --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'MCP client dependency restore failed.' }
    Copy-Item -LiteralPath $client -Destination $alias
    $references = @($client, 'DarkUI.dll', 'Grimoire.PluginSdk.dll', 'Grimoire.PluginRuntime.dll', 'Newtonsoft.Json.dll') | ForEach-Object {
        if ([IO.Path]::IsPathRooted($_)) { "/reference:$_" } else { "/reference:$(Join-Path $testOutput $_)" }
    }
    & $compiler /nologo /target:exe /platform:x86 /langversion:5 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll $references "/out:$hostExecutable" (Join-Path $PSScriptRoot 'OfficialMcpClientHost.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Official MCP client host compilation failed.' }
    Copy-Item -LiteralPath "$client.config" -Destination "$hostExecutable.config"
    $clientArguments = @('client.mjs', $hostExecutable)
    if ($PluginPath) {
        $resolvedPlugin = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($PluginPath)) { $PluginPath } else { Join-Path $repository $PluginPath }))
        if (-not (Test-Path -LiteralPath $resolvedPlugin -PathType Leaf)) { throw 'The supplied official plugin DLL is missing.' }
        $clientArguments += $resolvedPlugin
    }
    & node @clientArguments
    if ($LASTEXITCODE -ne 0) { throw 'Official MCP client end-to-end test failed.' }
}
finally {
    foreach ($temporary in @($alias, $hostExecutable, "$hostExecutable.config")) {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
    Pop-Location
}
