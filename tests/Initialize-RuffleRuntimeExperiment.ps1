[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$BaselineOutputDirectory,
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [ValidateSet('0.7.1', '0.8.0')][string]$Version = '0.8.0'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$boundary = [IO.Path]::GetFullPath((Join-Path $root 'app/obj')).TrimEnd('\') + '\'
function Resolve-ExperimentPath([string]$Path) {
    $resolved = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path $root $Path }))
    if (-not $resolved.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { throw 'Runtime experiments must stay under app/obj.' }
    $ancestor = $resolved
    while ($ancestor -and $ancestor.Length -ge $boundary.TrimEnd('\').Length) {
        if ((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Runtime experiment paths must not traverse links.'
        }
        $ancestor = Split-Path -Parent $ancestor
    }
    return $resolved
}
$source = Resolve-ExperimentPath $BaselineOutputDirectory
$destination = Resolve-ExperimentPath $OutputDirectory
if ((Test-Path -LiteralPath $destination) -or $destination.StartsWith($source.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use a new, separate experiment directory; existing output will not be overwritten.'
}
if (-not (Test-Path -LiteralPath (Join-Path $source 'Grimoire Exodus.exe'))) { throw 'Build the isolated baseline first.' }
if (@(Get-ChildItem -LiteralPath $source -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) {
    throw 'The baseline payload must not contain links.'
}
$catalog = Get-Content -LiteralPath (Join-Path $root 'app/Runtime/RufflePackages.json') -Raw | ConvertFrom-Json
$package = @($catalog.packages | Where-Object { $_.version -ceq $Version })
if ($catalog.schemaVersion -ne 1 -or $package.Count -ne 1 -or
    $package[0].url -cne "https://registry.npmjs.org/@ruffle-rs/ruffle/-/ruffle-$Version.tgz" -or
    $package[0].archiveSha256 -cnotmatch '^[A-F0-9]{64}$') { throw 'Invalid pinned runtime catalog.' }
$package = $package[0]
$files = @($package.files.PSObject.Properties)
if ($files.Count -lt 4 -or $files.Count -gt 16 -or 'ruffle.js' -cnotin $files.Name -or
    'LICENSE_MIT' -cnotin $files.Name -or 'LICENSE_APACHE' -cnotin $files.Name) { throw 'Incomplete pinned runtime experiment.' }
foreach ($file in $files) {
    if ($file.Name -cnotmatch '^[A-Za-z0-9_.-]+$' -or $file.Name.Contains('..') -or $file.Value -cnotmatch '^[A-F0-9]{64}$') {
        throw 'Unsafe pinned runtime member.'
    }
}
$cache = Resolve-ExperimentPath (Join-Path $boundary 'ruffle-experiment-cache')
New-Item -ItemType Directory -Force $cache | Out-Null
$archive = Join-Path $cache "ruffle-$Version.tgz"
if (-not (Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -Uri $package.url -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -cne $package.archiveSha256) { throw 'Pinned runtime archive hash mismatch.' }
New-Item -ItemType Directory -Path $destination | Out-Null
Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $destination -Recurse
$runtime = Resolve-ExperimentPath (Join-Path $destination 'Ruffle')
if (Test-Path -LiteralPath $runtime) { Remove-Item -LiteralPath $runtime -Recurse -Force }
New-Item -ItemType Directory -Path $runtime | Out-Null
$extract = Resolve-ExperimentPath (Join-Path $destination ('runtime-extract-' + [Guid]::NewGuid().ToString('N')))
New-Item -ItemType Directory -Path $extract | Out-Null
try {
    $members = @($files | ForEach-Object { 'package/' + $_.Name })
    & tar.exe -xf $archive -C $extract @members
    if ($LASTEXITCODE -ne 0) { throw 'Extracting the pinned runtime experiment failed.' }
    foreach ($file in $files) {
        $path = Join-Path (Join-Path $extract 'package') $file.Name
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $file.Value) { throw 'Pinned runtime member hash mismatch.' }
        Copy-Item -LiteralPath $path -Destination (Join-Path $runtime $file.Name)
    }
}
finally {
    $checkedExtract = Resolve-ExperimentPath $extract
    if (Test-Path -LiteralPath $checkedExtract) { Remove-Item -LiteralPath $checkedExtract -Recurse -Force }
}
if ((Get-FileHash -LiteralPath (Join-Path $source 'Grimoire Exodus.exe')).Hash -ne
    (Get-FileHash -LiteralPath (Join-Path $destination 'Grimoire Exodus.exe')).Hash) { throw 'The experiment changed the native integration binary.' }
Write-Output "PASS: prepared pinned Ruffle $Version experiment with identical native integration and both licenses."
