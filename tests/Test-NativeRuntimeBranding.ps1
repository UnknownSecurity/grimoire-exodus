[CmdletBinding()]
param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if(!$OutputDirectory){$OutputDirectory=Join-Path $root 'app/bin/Release/x64'}
$native=Join-Path $OutputDirectory 'RuffleNative'
$library=Join-Path $native 'exodus_ruffle.dll'
$version=[Diagnostics.FileVersionInfo]::GetVersionInfo($library)
if($version.ProductName -cne 'Grimoire Exodus' -or $version.FileDescription -cne 'Exodus Native Ruffle Engine' -or $version.CompanyName -cne 'Grimoire Exodus' -or $version.OriginalFilename -cne 'exodus_ruffle.dll'){
    throw 'The native product metadata has not been rebranded.'
}
if(!$version.LegalCopyright.Contains('Ruffle contributors')){throw 'Native copyright notices were removed.'}
$catalog=Get-Content -LiteralPath (Join-Path $native 'runtime.json') -Raw|ConvertFrom-Json
if($catalog.testHooks){throw 'Branding validation requires a production runtime.'}
if($catalog.brandIconSha256 -cne (Get-FileHash -LiteralPath (Join-Path $root 'app/Resources/Brand/grimoire-exodus.ico')).Hash){throw 'The runtime was built with a different product icon.'}
$text=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($library))
foreach($old in @('GrimCodex Ruffle will restart','GrimCodex Ruffle has to close','GrimCodex Ruffle is using','Starting GrimCodex again','[GPU DEVICE LOST] GrimCodex','[RUST PANIC] GrimCodex')){
    if($text.Contains($old)){throw 'An inherited native product label remains.'}
}
foreach($marker in @('__exodus_test_ui_theme','__exodus_test_memory','__exodus_test_gpu_resources')){
    if($text.Contains($marker)){throw 'The production runtime contains test-only UI or diagnostic hooks.'}
}
$notice=Get-Content -LiteralPath (Join-Path $native 'NOTICE.md') -Raw
if(!$notice.Contains('GrimCodex Ruffle') -or !$notice.Contains('GPL-3.0')){throw 'Required source provenance and license notices are missing.'}
if((Get-Content -LiteralPath (Join-Path $root 'app/Resources/Home/index.html') -Raw).Contains('GrimCodex')){throw 'The Home product UI still contains inherited branding.'}
Write-Output 'PASS: Exodus native product labels, metadata and icon; production hooks excluded; third-party notices retained.'
