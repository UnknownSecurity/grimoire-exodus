[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$catalog=Get-Content -LiteralPath (Join-Path $root 'app/Runtime/RufflePackages.json') -Raw|ConvertFrom-Json
if($catalog.schemaVersion -ne 1 -or $catalog.defaultVersion -cne '0.7.1' -or $catalog.packages.Count -ne 2){throw 'Unexpected runtime promotion or catalog shape.'}
if(@($catalog.packages.version|Sort-Object -Unique).Count -ne 2){throw 'Duplicate runtime package identities.'}
foreach($package in $catalog.packages) {
    if($package.url -cne "https://registry.npmjs.org/@ruffle-rs/ruffle/-/ruffle-$($package.version).tgz" -or
        $package.commit -cnotmatch '^[a-f0-9]{40}$' -or $package.archiveSha256 -cnotmatch '^[A-F0-9]{64}$'){throw 'Invalid runtime provenance.'}
    $files=@($package.files.PSObject.Properties)
    foreach($file in $files){if($file.Name -cnotmatch '^[A-Za-z0-9_.-]+$' -or $file.Name.Contains('..') -or $file.Value -cnotmatch '^[A-F0-9]{64}$'){throw 'Invalid runtime member pin.'}}
    foreach($required in @('ruffle.js','LICENSE_MIT','LICENSE_APACHE')){if($required -cnotin $files.Name){throw 'Pinned runtime is missing code/license members.'}}
}
$default=$catalog.packages|Where-Object{$_.version -ceq $catalog.defaultVersion}
$requiredNames=@($default.files.PSObject.Properties.Name|Sort-Object)
foreach($source in @('app/Grimoire.Utils/UpdateService.cs','app/Grimoire.Updater/Program.cs')){
    $text=Get-Content -LiteralPath (Join-Path $root $source) -Raw
    $names=@([regex]::Matches($text,'Path.Combine\("Ruffle", "([^"]+)"\)')|ForEach-Object{$_.Groups[1].Value}|Sort-Object -Unique)
    if(@(Compare-Object $requiredNames $names).Count){throw 'Production runtime and updater payload requirements are out of sync.'}
}
$build=Get-Content -LiteralPath (Join-Path $root 'exodus.ps1') -Raw
$staged=@([regex]::Matches($build,'"Ruffle\\([^"]+)"')|ForEach-Object{$_.Groups[1].Value}|Sort-Object -Unique)
if(@(Compare-Object $requiredNames $staged).Count){throw 'Production runtime and build/staging requirements are out of sync.'}
Write-Output 'PASS: baseline/candidate pins and licenses are bounded; production build/staging/client/updater file requirements remain synchronized with the retained default.'
