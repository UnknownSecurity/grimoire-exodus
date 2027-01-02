[CmdletBinding()]
param([ValidateSet('Debug','Release')][string]$Configuration = 'Debug', [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = if(!$OutputDirectory){Join-Path $root "app/bin/$Configuration"}else{
    [IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $root $OutputDirectory}))
}
$client = Join-Path $output 'Grimoire Exodus.exe'
$probe = Join-Path $output 'Grimoire.dll'
$executable = Join-Path $output 'LegacyStatementCommandsSmoke.exe'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
if ((Test-Path -LiteralPath $probe) -or (Test-Path -LiteralPath $executable)) { throw 'An existing statement test probe will not be overwritten.' }
$references = @('System.dll','System.Core.dll','System.Windows.Forms.dll', $client)
$references += @('Newtonsoft.Json.dll','AxInterop.ShockwaveFlashObjects.dll','Interop.ShockwaveFlashObjects.dll') | ForEach-Object { Join-Path $output $_ }
Copy-Item -LiteralPath $client -Destination $probe
try {
    $arguments = $references | ForEach-Object { '/reference:' + $_ }
    & $compiler /nologo /target:exe /platform:x86 $arguments "/out:$executable" (Join-Path $PSScriptRoot 'LegacyStatementCommandsSmoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compiling the legacy statement smoke test failed.' }
    & $executable
    if ($LASTEXITCODE -ne 0) { throw 'Legacy statement behavior validation failed.' }
} finally {
    foreach ($path in @($probe,$executable)) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force } }
}
