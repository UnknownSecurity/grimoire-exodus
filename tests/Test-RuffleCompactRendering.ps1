[CmdletBinding()]
param([ValidateSet('Debug','Release')][string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root "app/bin/$Configuration"
$artifacts = Join-Path $root 'app/obj/compact-rendering'
New-Item -ItemType Directory -Force $artifacts | Out-Null
$swf = Join-Path $artifacts 'fixture.swf'
& (Join-Path $root 'game-client/Build-DesktopSwf.ps1') -EntryPoint tests/fixtures/RuffleCompactRenderingFixture.as -OutputPath $swf
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$client = Join-Path $output 'Grimoire Exodus.exe'
$probe = Join-Path $output 'Grimoire.dll'
$test = Join-Path $output "RuffleCompactRenderingSmoke-$PID.exe"
if (Test-Path -LiteralPath $probe) { throw 'An assembly probe already exists.' }
$references = @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll', $client)
$references += @('Newtonsoft.Json.dll','AxInterop.ShockwaveFlashObjects.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll') | ForEach-Object { Join-Path $output $_ }
Copy-Item -LiteralPath $client -Destination $probe
try {
    $arguments = $references | ForEach-Object { '/reference:' + $_ }
    & $compiler /nologo /target:exe /platform:x86 $arguments "/out:$test" (Join-Path $PSScriptRoot 'RuffleCompactRenderingSmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compiling the compact rendering fixture failed.' }
    & $test $swf $artifacts
    if ($LASTEXITCODE -ne 0) { throw 'Compact rendering validation failed.' }
} finally {
    foreach ($path in @($probe,$test)) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force } }
}
