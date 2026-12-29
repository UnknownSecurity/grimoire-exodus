[CmdletBinding()]
param(
    [string]$StageDirectory = 'installer/obj/stage',
    [string]$PackageDirectory = 'dist'
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$stage = [IO.Path]::GetFullPath((Join-Path $repository $StageDirectory))
$packages = [IO.Path]::GetFullPath((Join-Path $repository $PackageDirectory))
$assemblyInfo = Get-Content -LiteralPath (Join-Path $repository 'app/Properties/AssemblyInfo.cs') -Raw
$version = [regex]::Match($assemblyInfo, 'AssemblyFileVersion\("(\d+\.\d+\.\d+)\.\d+"\)').Groups[1].Value
if (-not $version) { throw 'Cannot determine the package version.' }
$installer = Join-Path $packages "Grimoire-Exodus-Setup-$version.msi"
$portable = Join-Path $packages "Grimoire-Exodus-Portable-$version.zip"
$scratch = Join-Path $repository ('.tools/package-check-' + [Guid]::NewGuid().ToString('N'))
$dark = Join-Path $repository '.tools/wix314/dark.exe'
$required = @(
    'Grimoire Exodus.exe', 'Grimoire.Updater.exe', 'Grimoire.PluginSdk.dll',
    'Flash.ocx', 'grimoire-exodus.swf', 'Resources/Shell/index.html', 'RELEASE-NOTES.md',
    'OfficialPlugins/Grimoire.Official.Mcp.dll',
    'OfficialPlugins/Grimoire.Official.ControlCenter.dll',
    'OfficialPlugins/README.md', 'OfficialPlugins/MCP-SETUP.md',
    'OfficialPlugins/SDK-REFERENCE.md'
)
foreach ($file in @($installer, $portable, $dark)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw 'A release package or WiX decompiler is missing.' }
}
foreach ($file in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $stage $file) -PathType Leaf)) { throw "The staged release is missing $file." }
}
if ((Test-Path -LiteralPath (Join-Path $stage 'Plugins')) -or (Test-Path -LiteralPath (Join-Path $stage 'Grimoire.dll'))) {
    throw 'The release contains an auto-load plugin directory or test assembly probe.'
}
foreach ($name in @('Grimoire Exodus.exe', 'Grimoire.Updater.exe')) {
    if ([version][Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $stage $name)).FileVersion -ne [version]"$version.0") {
        throw 'Client and updater package versions are not synchronized.'
    }
}
if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage 'Grimoire Exodus.exe')).Name -ne 'Grimoire') {
    throw 'The legacy client assembly identity changed.'
}
$sdk = Join-Path $stage 'Grimoire.PluginSdk.dll'
if ([Reflection.AssemblyName]::GetAssemblyName($sdk).Version -ne [version]'1.0.0.0' -or
    [Diagnostics.FileVersionInfo]::GetVersionInfo($sdk).FileVersion -ne '1.2.0.0') {
    throw 'The package does not contain the compatible SDK 1.2 library.'
}
foreach ($guide in @('README.md', 'MCP-SETUP.md', 'SDK-REFERENCE.md')) {
    if ((Get-FileHash -LiteralPath (Join-Path $stage "OfficialPlugins/$guide")).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $repository "docs/official-plugins/$guide")).Hash) {
        throw 'A packaged plugin guide is stale.'
    }
    $content = Get-Content -LiteralPath (Join-Path $stage "OfficialPlugins/$guide") -Raw
    foreach ($link in [regex]::Matches($content, '\]\(([^)]+)\)')) {
        $target = $link.Groups[1].Value
        if ($target -notmatch '^(https?://|#)' -and -not (Test-Path -LiteralPath (Join-Path $stage "OfficialPlugins/$target"))) {
            throw 'A packaged plugin guide has a broken local link.'
        }
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$stagePrefix = $stage.TrimEnd('\') + '\'
$staged = @{}
foreach ($file in Get-ChildItem -LiteralPath $stage -Recurse -File) {
    $relative = $file.FullName.Substring($stagePrefix.Length).Replace('\', '/')
    if ($file.Name -match '^(account-vault\.json|accounts\.vault|repository-login\.json|\.env)$') {
        throw 'Private application data is present in release staging.'
    }
    $staged[$relative] = $file.FullName
}

# Compare the bundled Community Bot payload only with the repository-owned source.
# Do not print bot names or corpus counts, including on failure.
$botRoot = [IO.Path]::GetFullPath((Join-Path $repository 'app/Bot')).TrimEnd('\') + '\'
$bots = @{}
foreach ($file in Get-ChildItem -LiteralPath $botRoot -Recurse -File) {
    $relative = 'Bot/' + $file.FullName.Substring($botRoot.Length).Replace('\', '/')
    $bots[$relative] = $file.FullName
}
if (@($staged.Keys | Where-Object { $_.StartsWith('Bot/', [StringComparison]::OrdinalIgnoreCase) }).Count -ne $bots.Count) {
    throw 'The Community Bot payload differs from repository-controlled material.'
}
foreach ($relative in $bots.Keys) {
    if (-not $staged.ContainsKey($relative) -or
        (Get-FileHash -LiteralPath $bots[$relative]).Hash -ne (Get-FileHash -LiteralPath $staged[$relative]).Hash) {
        throw 'The Community Bot payload differs from repository-controlled material.'
    }
}

$zip = [IO.Compression.ZipFile]::OpenRead($portable)
try {
    $entries = @{}
    foreach ($entry in $zip.Entries) {
        if ($entry.FullName.EndsWith('/')) { continue }
        $relative = $entry.FullName.Replace('\', '/')
        if ($entries.ContainsKey($relative) -or -not $staged.ContainsKey($relative)) {
            throw 'The portable ZIP contains unexpected or duplicate files.'
        }
        $entries[$relative] = $true
        if ($entry.Length -ne (Get-Item -LiteralPath $staged[$relative]).Length) { throw 'A portable file differs from staging.' }
        $stream = $entry.Open()
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $actual = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
        finally { $stream.Dispose(); $sha.Dispose() }
        if ($actual -ne (Get-FileHash -LiteralPath $staged[$relative] -Algorithm SHA256).Hash) { throw 'A portable file differs from staging.' }
    }
    if ($entries.Count -ne $staged.Count) { throw 'The portable ZIP is incomplete.' }
}
finally { $zip.Dispose() }

try {
    New-Item -ItemType Directory -Path $scratch -Force | Out-Null
    $extracted = Join-Path $scratch 'msi'
    $source = Join-Path $scratch 'package.wxs'
    & $dark -nologo -sui -x $extracted -o $source $installer *> (Join-Path $scratch 'decompile.log')
    if ($LASTEXITCODE -ne 0) { throw 'MSI payload decompilation failed.' }
    [xml]$xml = Get-Content -LiteralPath $source -Raw
    $ns = [Xml.XmlNamespaceManager]::new($xml.NameTable)
    $ns.AddNamespace('w', 'http://schemas.microsoft.com/wix/2006/wi')
    if ($xml.SelectSingleNode('//w:Product', $ns).Version -ne $version -or
        $null -eq $xml.SelectSingleNode('//w:Feature[@Id="DesktopShortcutFeature"]', $ns) -or
        $null -eq $xml.SelectSingleNode('//w:CustomAction[@Id="LaunchApplication"]', $ns) -or
        ($null -eq $xml.SelectSingleNode('//w:Upgrade', $ns) -and $null -eq $xml.SelectSingleNode('//w:MajorUpgrade', $ns))) {
        throw 'MSI version, shortcuts, launch choice or upgrade metadata is missing.'
    }
    $directories = @{}
    foreach ($directory in $xml.SelectNodes('//w:Directory', $ns)) { $directories[$directory.Id] = $directory }
    $msiFiles = @{}
    foreach ($file in $xml.SelectNodes('//w:File', $ns)) {
        $directory = $file.ParentNode.ParentNode
        if ($directory.LocalName -eq 'DirectoryRef') { $directory = $directories[$directory.Id] }
        $parts = [Collections.Generic.List[string]]::new()
        while ($directory -and $directory.Id -ne 'INSTALLFOLDER') {
            if ($directory.LocalName -ne 'Directory') { throw 'An MSI file has an unexpected location.' }
            $parts.Insert(0, $directory.Name)
            $directory = $directory.ParentNode
        }
        if (-not $directory) { throw 'An MSI file is outside the application directory.' }
        $parts.Add($file.Name)
        $relative = [string]::Join('/', $parts)
        if ($msiFiles.ContainsKey($relative) -or -not $staged.ContainsKey($relative)) { throw 'The MSI contains unexpected or duplicate files.' }
        $payload = [IO.Path]::GetFullPath($file.Source)
        if (-not $payload.StartsWith($scratch.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'MSI extraction escaped test scratch space.' }
        if ((Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $staged[$relative] -Algorithm SHA256).Hash) {
            throw 'An MSI payload file differs from staging.'
        }
        $msiFiles[$relative] = $true
    }
    if ($msiFiles.Count -ne $staged.Count) { throw 'The MSI payload is incomplete.' }
}
finally {
    $allowed = [IO.Path]::GetFullPath((Join-Path $repository '.tools')).TrimEnd('\') + '\'
    $resolved = [IO.Path]::GetFullPath($scratch)
    if (-not $resolved.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase) -or
        -not [IO.Path]::GetFileName($resolved).StartsWith('package-check-', [StringComparison]::Ordinal)) {
        throw 'Refusing package-check cleanup outside owned scratch space.'
    }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
Write-Output 'PASS: installer/ZIP byte parity, SDK identity/version, official plugins, offline guides, Community Bot provenance and MSI metadata.'
