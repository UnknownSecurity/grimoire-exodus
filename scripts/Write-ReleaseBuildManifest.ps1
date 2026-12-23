[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$StageDirectory,
    [Parameter(Mandatory)][string]$PortablePackage,
    [Parameter(Mandatory)][string]$InstallerPackage,
    [Parameter(Mandatory)][version]$Version,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
$files = [ordered]@{}
foreach ($name in @('Grimoire Exodus.exe', 'grimoire-exodus.swf', 'Grimoire.PluginSdk.dll', 'Resources/Shell/index.html')) {
    $files[$name] = (Get-FileHash -LiteralPath (Join-Path $StageDirectory $name) -Algorithm SHA256).Hash.ToLowerInvariant()
}
$manifest = [ordered]@{
    schemaVersion = 1
    version = $Version.ToString()
    portableSha256 = (Get-FileHash -LiteralPath $PortablePackage -Algorithm SHA256).Hash.ToLowerInvariant()
    installerSha256 = (Get-FileHash -LiteralPath $InstallerPackage -Algorithm SHA256).Hash.ToLowerInvariant()
    files = $files
}
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Destination), ($manifest | ConvertTo-Json -Depth 3), [Text.UTF8Encoding]::new($false))
