[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet("build", "dev", "runtime", "installer", "appimage", "linux", "version", "plugin", "help", "man")]
    [string]$Command = "help",
    [ValidateSet("Debug", "Release", "All")]
    [string]$Configuration = "Debug",
    [ValidateSet("major", "minor", "patch", "revision")]
    [string]$Part = "patch",
    [string]$Name = "ExodusPlugin",
    [string]$OutputDirectory,
    [ValidateSet("Unified", "x86", "x64")]
    [string]$Architecture = "Unified",
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"
$script:RootDirectory = $PSScriptRoot
$script:SolutionPath = Join-Path $script:RootDirectory "app\Grimoire Exodus.sln"
$script:AssemblyInfoPath = Join-Path $script:RootDirectory "app\Properties\AssemblyInfo.cs"
$script:UpdaterAssemblyInfoPath = Join-Path $script:RootDirectory "app\Grimoire.Updater\Properties\AssemblyInfo.cs"
$script:ProjectPath = Join-Path $script:RootDirectory "app\Grimoire.csproj"
$script:ManifestPath = Join-Path $script:RootDirectory "app\Grimoire.manifest"
$script:ProgramPath = Join-Path $script:RootDirectory "app\Grimoire\Program.cs"
$script:FlashRuntimeUrl = "https://github.com/darktohka/clean-flash-builds/releases/download/v1.54/ChineseFlash-Patched-Win-34.0.0.376.7z"
$script:FlashArchiveHash = "19A8D1036110AF024DC877CA96A9184835C3E944FB14CA8D509662F00BF1BD31"
$script:FlashOcxHash = "4E1CAA0B6805E5D4E4F737C4389B8E94E92CA49E7D7AEF17C3773A9D744DCC42"
$script:FlashRuntimePath = Join-Path $script:RootDirectory "app\Runtime\Flash\Flash.ocx"
$script:RuffleCatalog = Get-Content -LiteralPath (Join-Path $script:RootDirectory 'app\Runtime\RufflePackages.json') -Raw | ConvertFrom-Json
$ruffleMatches = @($script:RuffleCatalog.packages | Where-Object { $_.version -ceq $script:RuffleCatalog.defaultVersion })
if ($script:RuffleCatalog.schemaVersion -ne 1 -or $ruffleMatches.Count -ne 1) { throw 'Invalid pinned Ruffle catalog selection.' }
$script:RufflePackage = $ruffleMatches[0]
if ($script:RufflePackage.version -cnotmatch '^\d+\.\d+\.\d+$' -or
    $script:RufflePackage.url -cne "https://registry.npmjs.org/@ruffle-rs/ruffle/-/ruffle-$($script:RufflePackage.version).tgz" -or
    $script:RufflePackage.archiveSha256 -cnotmatch '^[A-F0-9]{64}$') { throw 'Invalid pinned Ruffle archive identity.' }
$script:RuffleRuntimeUrl = $script:RufflePackage.url
$script:RuffleArchiveHash = $script:RufflePackage.archiveSha256
$script:RuffleRuntimePath = Join-Path $script:RootDirectory "app\Runtime\Ruffle"
$script:RuffleRuntimeFiles = [ordered]@{}
foreach ($file in $script:RufflePackage.files.PSObject.Properties) {
    if ($file.Name -cnotmatch '^[A-Za-z0-9_.-]+$' -or $file.Name.Contains('..') -or $file.Value -cnotmatch '^[A-F0-9]{64}$') { throw 'Invalid pinned Ruffle member.' }
    $script:RuffleRuntimeFiles[$file.Name] = $file.Value
}
if ($script:RuffleRuntimeFiles.Count -lt 4 -or -not $script:RuffleRuntimeFiles.Contains('ruffle.js') -or
    -not $script:RuffleRuntimeFiles.Contains('LICENSE_MIT') -or -not $script:RuffleRuntimeFiles.Contains('LICENSE_APACHE')) { throw 'Incomplete pinned Ruffle package.' }
$script:DesktopSwfPath = Join-Path $script:RootDirectory "game-client\grimoire-exodus.swf"
$script:DesktopSwfHash = "AF55D39132F205BA431070F0F3945A97955DA682ADA3BABC4725C0A016D97E4E"
$script:WixUrl = "https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip"
$script:WixArchiveHash = "6AC824E1642D6F7277D0ED7EA09411A508F6116BA6FAE0AA5F2C7DAA2FF43D31"

function Show-ExodusBanner {
    $banner = @'
  ____ ____  ___ __  __  ___ ___ ____  _____
 / ___|  _ \|_ _|  \/  |/ _ \_ _|  _ \| ____|
| |  _| |_) || || |\/| | | | | || |_) |  _|
| |_| |  _ < | || |  | | |_| | ||  _ <| |___
 \____|_| \_\___|_|  |_|\___/___|_| \_\_____|

 _____ __  _____  ____  _   _ ____
| ____|\ \/ / _ \|  _ \| | | / ___|
|  _|   \  / | | | | | | | | \___ \
| |___  /  \ |_| | |_| | |_| |___) |
|_____|/_/\_\___/|____/ \___/|____/
'@
    Write-Host $banner -ForegroundColor Magenta
    Write-Host "Grimoire Exodus developer CLI" -ForegroundColor DarkMagenta
    Write-Host ""
}

function Show-ExodusHelp {
    Show-ExodusBanner
    Write-Host "Usage: .\exodus.ps1 <command> [options]"
    Write-Host ""
    Write-Host "Commands:"
    Write-Host "  build    Restore and build Debug, Release, or both configurations."
    Write-Host "  dev      Build Debug with detailed output, then launch the client."
    Write-Host "  runtime  Acquire and verify the private app-local Flash runtime."
    Write-Host "  installer Build Release, official plugins, Windows MSI and portable ZIP."
    Write-Host "  appimage Build the Release configuration and Linux x86_64 AppImage."
    Write-Host "  linux    Build Linux AppImage, Debian, and Arch packages in WSL."
    Write-Host "  version  Increment the four-part application version."
    Write-Host "  plugin   Create an empty plugin development workspace."
    Write-Host "  help     Show this quick reference."
    Write-Host "  man      Show the detailed command manual."
    Write-Host ""
    Write-Host "Examples:"
    Write-Host "  .\exodus.ps1 build -Configuration Debug"
    Write-Host "  .\exodus.ps1 build -Configuration Release"
    Write-Host "  .\exodus.ps1 build -Configuration All"
    Write-Host "  .\exodus.ps1 dev"
    Write-Host "  .\exodus.ps1 runtime"
    Write-Host "  .\exodus.ps1 installer"
    Write-Host "  .\exodus.ps1 appimage"
    Write-Host "  .\exodus.ps1 linux"
    Write-Host "  .\exodus.ps1 version -Part patch"
    Write-Host "  .\exodus.ps1 plugin -Name MyPlugin"
}

function Show-ExodusManual {
    Show-ExodusHelp
    Write-Host ""
    Write-Host "Options:"
    Write-Host "  -Configuration Debug|Release|All"
    Write-Host "      Select the build configuration. The final directory contains only"
    Write-Host "      Grimoire Exodus.exe; its legacy Grimoire assembly identity is kept"
    Write-Host "      internally for binary compatibility."
    Write-Host ""
    Write-Host "  -NoRestore"
    Write-Host "      Skip NuGet package restore when dependencies are already available."
    Write-Host ""
    Write-Host "  runtime"
    Write-Host "      Downloads the pinned 32-bit Flash ActiveX runtime, verifies the"
    Write-Host "      archive and OCX SHA-256 hashes, and stages it for registration-free"
    Write-Host "      activation. Normal build and installer commands do this automatically."
    Write-Host ""
    Write-Host "  installer"
    Write-Host "      Produces dist\Grimoire-Exodus-Setup-<version>.msi and the matching"
    Write-Host "      Grimoire-Exodus-Portable-<version>.zip with official plugins and guides."
    Write-Host "      WiX 3.14.1 is"
    Write-Host "      downloaded as a hash-pinned local build tool when needed."
    Write-Host ""
    Write-Host "  appimage"
    Write-Host "      Builds Release, then uses WSL to package the Windows payload with"
    Write-Host "      a pinned self-contained Wine runtime. Linux uses the compatible"
    Write-Host "      legacy shell because Microsoft WebView2 is Windows-only."
    Write-Host ""
    Write-Host "  linux"
    Write-Host "      Builds the same isolated Release payload and Wine runtime as appimage,"
    Write-Host "      then emits AppImage, Debian (.deb), and Arch (.pkg.tar.zst) packages."
    Write-Host "      Install Linux packaging dependencies in WSL as described in linux/README.md."
    Write-Host ""
    Write-Host "  -Part major|minor|patch|revision"
    Write-Host "      Choose the version component to increment. Components to its right"
    Write-Host "      are reset to zero. AssemblyVersion and AssemblyFileVersion are kept"
    Write-Host "      in sync, and the version date is updated."
    Write-Host ""
    Write-Host "  -Name <plugin-name>"
    Write-Host "      Name the generated plugin project and entry class."
    Write-Host ""
    Write-Host "  -OutputDirectory <path>"
    Write-Host "      Use an isolated build output, or override the default"
    Write-Host "      plugin-workspaces\<name> destination for plugin scaffolding."
}

function Assert-FileHash([string]$Path, [string]$ExpectedHash, [string]$Description) {
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "$Description was not found: $Path"
    }

    $actualHash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    if ($actualHash -ne $ExpectedHash) {
        throw "$Description failed SHA-256 verification. Expected $ExpectedHash but found $actualHash."
    }
}

function Invoke-VerifiedDownload([string]$Uri, [string]$Destination, [string]$ExpectedHash, [string]$Description) {
    $parent = Split-Path -Parent $Destination
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    $partial = "$Destination.download"

    if (Test-Path -LiteralPath $partial) {
        Remove-Item -LiteralPath $partial -Force
    }

    Write-Host "Downloading $Description..." -ForegroundColor Cyan
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $client = New-Object Net.WebClient
    $client.Headers["User-Agent"] = "Grimoire-Exodus-Build/1.4.0"
    try {
        $client.DownloadFile($Uri, $partial)
    }
    finally {
        $client.Dispose()
    }

    Assert-FileHash $partial $ExpectedHash $Description
    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Force
    }
    Move-Item -LiteralPath $partial -Destination $Destination
}

function Get-BundledFlashRuntime {
    if (Test-Path -LiteralPath $script:FlashRuntimePath) {
        try {
            Assert-FileHash $script:FlashRuntimePath $script:FlashOcxHash "Bundled Flash runtime"
            Write-Host "Flash runtime: $($script:FlashRuntimePath)" -ForegroundColor DarkGray
            return $script:FlashRuntimePath
        }
        catch {
            Write-Host "Replacing an unverified Flash runtime." -ForegroundColor Yellow
            Remove-Item -LiteralPath $script:FlashRuntimePath -Force
        }
    }

    $cacheDirectory = Join-Path $script:RootDirectory ".tools\cache"
    $archive = Join-Path $cacheDirectory "ChineseFlash-Patched-Win-34.0.0.376.7z"
    if (Test-Path -LiteralPath $archive) {
        try {
            Assert-FileHash $archive $script:FlashArchiveHash "Flash runtime archive"
        }
        catch {
            Remove-Item -LiteralPath $archive -Force
        }
    }
    if (-not (Test-Path -LiteralPath $archive)) {
        Invoke-VerifiedDownload $script:FlashRuntimeUrl $archive $script:FlashArchiveHash "Flash runtime archive"
    }

    $temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    $extractDirectory = Join-Path $temporaryRoot ("grimoire-flash-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $extractDirectory | Out-Null
    try {
        $relativeOcx = "flash32/Flash32_34_0_0_376.ocx"
        $sevenZip = Get-Command 7z.exe -ErrorAction SilentlyContinue
        if ($sevenZip) {
            & $sevenZip.Source x $archive "-o$extractDirectory" $relativeOcx -y | Out-Null
        }
        else {
            $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
            if (-not $tar) {
                throw "Neither 7z.exe nor tar.exe is available to extract the Flash runtime archive."
            }
            & $tar.Source -xf $archive -C $extractDirectory $relativeOcx
        }
        if ($LASTEXITCODE -ne 0) {
            throw "Extracting the Flash runtime failed with exit code $LASTEXITCODE."
        }

        $extractedOcx = Join-Path $extractDirectory "flash32\Flash32_34_0_0_376.ocx"
        Assert-FileHash $extractedOcx $script:FlashOcxHash "Extracted Flash runtime"
        New-Item -ItemType Directory -Path (Split-Path -Parent $script:FlashRuntimePath) -Force | Out-Null
        Copy-Item -LiteralPath $extractedOcx -Destination $script:FlashRuntimePath -Force
        Assert-FileHash $script:FlashRuntimePath $script:FlashOcxHash "Bundled Flash runtime"
    }
    finally {
        $resolvedExtractDirectory = [IO.Path]::GetFullPath($extractDirectory)
        if ($resolvedExtractDirectory.StartsWith($temporaryRoot, [StringComparison]::OrdinalIgnoreCase) -and
            (Test-Path -LiteralPath $resolvedExtractDirectory)) {
            Remove-Item -LiteralPath $resolvedExtractDirectory -Recurse -Force
        }
    }

    Write-Host "Flash runtime ready: $($script:FlashRuntimePath)" -ForegroundColor Green
    return $script:FlashRuntimePath
}

function Get-BundledFlashRuntime64 {
    $expected = '957898B6163D4A3E4E1ED72E71ADE5273EEB77498FA5F9A8351050258431CD49'
    $destination = Join-Path $script:RootDirectory 'app/Runtime/Flash64/Flash.ocx'
    if (Test-Path -LiteralPath $destination) {
        Assert-FileHash $destination $expected 'Bundled x64 Flash runtime'
        return
    }
    $archive = Join-Path $script:RootDirectory '.tools/cache/ChineseFlash-Patched-Win-34.0.0.376.7z'
    if (!(Test-Path -LiteralPath $archive)) { Invoke-VerifiedDownload $script:FlashRuntimeUrl $archive $script:FlashArchiveHash 'Flash runtime archive' }
    Assert-FileHash $archive $script:FlashArchiveHash 'Flash runtime archive'
    $extract = Join-Path $script:RootDirectory 'app/obj/flash64-extract'
    New-Item -ItemType Directory -Force -Path $extract | Out-Null
    & tar.exe -xf $archive -C $extract 'flash64/Flash64_34_0_0_376.ocx'
    if ($LASTEXITCODE) { throw 'Extracting the x64 Flash runtime failed.' }
    $file = Join-Path $extract 'flash64/Flash64_34_0_0_376.ocx'
    Assert-FileHash $file $expected 'Extracted x64 Flash runtime'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath $file -Destination $destination
}

function Build-Native64Output([string]$BuildConfiguration, [string]$Destination, [string]$MSBuild) {
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    $manifestDirectory = Join-Path $script:RootDirectory 'app/obj/native-manifests'
    New-Item -ItemType Directory -Force -Path $manifestDirectory | Out-Null
    $manifest = Join-Path $manifestDirectory 'Grimoire.x64.manifest'
    (Get-Content -LiteralPath $script:ManifestPath -Raw).Replace('processorArchitecture="x86"', 'processorArchitecture="amd64"') |
        Set-Content -LiteralPath $manifest -Encoding UTF8
    & $MSBuild $script:SolutionPath "/p:Configuration=$BuildConfiguration" '/p:Platform=Any CPU' '/p:Native64=true' "/p:NativeManifest=$manifest" "/p:OutputPath=$Destination" /m /v:minimal | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE) { throw 'Building the x64 application failed.' }
    Complete-BrandedOutput $BuildConfiguration $Destination | Out-Null
    Assert-FileHash (Join-Path $Destination 'Flash.ocx') '957898B6163D4A3E4E1ED72E71ADE5273EEB77498FA5F9A8351050258431CD49' 'Staged x64 Flash runtime'
}

function Get-BundledRuffleRuntime {
    $runtimeReady = $true
    foreach ($entry in $script:RuffleRuntimeFiles.GetEnumerator()) {
        $path = Join-Path $script:RuffleRuntimePath $entry.Key
        try {
            Assert-FileHash $path $entry.Value "Bundled Ruffle file $($entry.Key)"
        }
        catch {
            $runtimeReady = $false
            break
        }
    }
    if ($runtimeReady) {
        Write-Host "Ruffle runtime: verified official $($script:RufflePackage.version) package" -ForegroundColor DarkGray
        return $script:RuffleRuntimePath
    }

    $cacheDirectory = Join-Path $script:RootDirectory ".tools\cache"
    $archive = Join-Path $cacheDirectory "ruffle-$($script:RufflePackage.version).tgz"
    if (Test-Path -LiteralPath $archive) {
        try {
            Assert-FileHash $archive $script:RuffleArchiveHash "Ruffle runtime archive"
        }
        catch {
            Remove-Item -LiteralPath $archive -Force
        }
    }
    if (-not (Test-Path -LiteralPath $archive)) {
        Invoke-VerifiedDownload $script:RuffleRuntimeUrl $archive $script:RuffleArchiveHash "Ruffle runtime archive"
    }

    $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
    if (-not $tar) {
        throw "tar.exe is required to extract the pinned Ruffle runtime archive."
    }

    $temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    $extractDirectory = Join-Path $temporaryRoot ("grimoire-ruffle-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $extractDirectory | Out-Null
    try {
        $archiveMembers = @($script:RuffleRuntimeFiles.Keys | ForEach-Object { "package/$_" })
        & $tar.Source -xf $archive -C $extractDirectory @archiveMembers
        if ($LASTEXITCODE -ne 0) {
            throw "Extracting the Ruffle runtime failed with exit code $LASTEXITCODE."
        }

        New-Item -ItemType Directory -Path $script:RuffleRuntimePath -Force | Out-Null
        foreach ($entry in $script:RuffleRuntimeFiles.GetEnumerator()) {
            $source = Join-Path (Join-Path $extractDirectory "package") $entry.Key
            Assert-FileHash $source $entry.Value "Extracted Ruffle file $($entry.Key)"
            Copy-Item -LiteralPath $source -Destination (Join-Path $script:RuffleRuntimePath $entry.Key) -Force
            Assert-FileHash (Join-Path $script:RuffleRuntimePath $entry.Key) $entry.Value "Bundled Ruffle file $($entry.Key)"
        }
    }
    finally {
        $resolvedExtractDirectory = [IO.Path]::GetFullPath($extractDirectory)
        if ($resolvedExtractDirectory.StartsWith($temporaryRoot, [StringComparison]::OrdinalIgnoreCase) -and
            (Test-Path -LiteralPath $resolvedExtractDirectory)) {
            Remove-Item -LiteralPath $resolvedExtractDirectory -Recurse -Force
        }
    }

    Write-Host "Ruffle runtime ready: official $($script:RufflePackage.version) package" -ForegroundColor Green
    return $script:RuffleRuntimePath
}

function Get-MSBuildPath {
    $programFilesX86 = [Environment]::GetFolderPath("ProgramFilesX86")
    $vswhere = Join-Path $programFilesX86 "Microsoft Visual Studio\Installer\vswhere.exe"
    $msbuild = $null

    if (Test-Path -LiteralPath $vswhere) {
        $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" |
            Select-Object -First 1
    }

    if (-not $msbuild) {
        $fallbacks = @(
            (Join-Path $programFilesX86 "Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe"),
            (Join-Path $programFilesX86 "Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe"),
            (Join-Path $programFilesX86 "Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe"),
            (Join-Path $programFilesX86 "Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe")
        )
        $msbuild = $fallbacks | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }

    if (-not $msbuild) {
        throw "MSBuild 17 was not found. Install Visual Studio 2022 Build Tools with the .NET desktop build tools workload."
    }
    return $msbuild
}

function Invoke-NuGetRestore([string]$MSBuild) {
    if ($NoRestore) {
        Write-Host "Skipping dependency restore." -ForegroundColor DarkGray
        return
    }
    Write-Host "Restoring dependencies..." -ForegroundColor Cyan
    & $MSBuild $script:SolutionPath /t:Restore /p:RestorePackagesConfig=true /m /v:minimal |
        ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) {
        throw "NuGet restore failed with exit code $LASTEXITCODE."
    }
}

function Get-DefaultBuildOutputDirectory([string]$BuildConfiguration) {
    return Join-Path $script:RootDirectory "app\bin\$BuildConfiguration"
}

function Assert-DefaultBuildOutputAvailable([string]$OutputDirectory) {
    if (-not (Test-Path -LiteralPath $OutputDirectory)) {
        return
    }

    $outputItem = Get-Item -LiteralPath $OutputDirectory -Force
    if (($outputItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "The default build output is a reparse point and cannot be replaced safely: $OutputDirectory"
    }

    foreach ($file in Get-ChildItem -LiteralPath $OutputDirectory -File -Recurse -Force) {
        $stream = $null
        try {
            $stream = [IO.File]::Open(
                $file.FullName,
                [IO.FileMode]::Open,
                [IO.FileAccess]::Read,
                [IO.FileShare]::None)
        }
        catch {
            throw "The $($outputItem.Name) build output is currently in use. Close the Grimoire instance running from that folder, or build safely to another folder with -OutputDirectory. No build files were changed."
        }
        finally {
            if ($null -ne $stream) {
                $stream.Dispose()
            }
        }
    }
}

function Publish-DefaultBuildOutput([string]$StagingDirectory, [string]$OutputDirectory) {
    $parentDirectory = Split-Path -Parent $OutputDirectory
    $directoryName = Split-Path -Leaf $OutputDirectory
    $backupDirectory = Join-Path $parentDirectory ".$directoryName.backup-$([Guid]::NewGuid().ToString('N'))"
    $movedExistingOutput = $false
    $published = $false

    New-Item -ItemType Directory -Path $parentDirectory -Force | Out-Null
    try {
        if (Test-Path -LiteralPath $OutputDirectory) {
            Move-Item -LiteralPath $OutputDirectory -Destination $backupDirectory
            $movedExistingOutput = $true
        }
        Move-Item -LiteralPath $StagingDirectory -Destination $OutputDirectory
        $published = $true
    }
    catch {
        if (-not (Test-Path -LiteralPath $OutputDirectory) -and $movedExistingOutput -and (Test-Path -LiteralPath $backupDirectory)) {
            Move-Item -LiteralPath $backupDirectory -Destination $OutputDirectory
        }
        throw "The completed build could not replace the default output safely. The previous output was restored. $($_.Exception.Message)"
    }
    finally {
        if ($published -and (Test-Path -LiteralPath $backupDirectory)) {
            try {
                Remove-Item -LiteralPath $backupDirectory -Recurse -Force
            }
            catch {
                Write-Warning "The build succeeded, but its temporary backup could not be removed: $backupDirectory"
            }
        }
    }
}

function Assert-CompleteBuildOutput([string]$OutputDirectory) {
    $requiredFiles = @(
        "Grimoire Exodus.exe",
        "Grimoire.Updater.exe",
        "Grimoire.PluginSdk.dll",
        "Grimoire.PluginRuntime.dll",
        "Microsoft.CodeAnalysis.dll",
        "Microsoft.CodeAnalysis.CSharp.dll",
        "System.Collections.Immutable.dll",
        "System.Reflection.Metadata.dll",
        "System.Text.Encoding.CodePages.dll",
        "Flash.ocx",
        "grimoire-exodus.swf",
        "Microsoft.Web.WebView2.Core.dll",
        "Microsoft.Web.WebView2.WinForms.dll",
        "Ruffle\ruffle.js",
        "Ruffle\172de42e6619eac8f371.wasm",
        "Ruffle\878d548199cddef07035.wasm",
        "runtimes\win-x86\native\WebView2Loader.dll",
        "Resources\Home\index.html",
        "Resources\Ruffle\index.html"
    )
    foreach ($requiredFile in $requiredFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $OutputDirectory $requiredFile) -PathType Leaf)) {
            throw "The build output is incomplete and was not published. Missing: $requiredFile"
        }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $OutputDirectory "Bot") -PathType Container)) {
        throw "The build output is incomplete and was not published. Missing: Bot"
    }
}

function Complete-BrandedOutput([string]$BuildConfiguration, [string]$RequestedOutputDirectory) {
    $outputDirectory = if ([string]::IsNullOrWhiteSpace($RequestedOutputDirectory)) {
        Get-DefaultBuildOutputDirectory $BuildConfiguration
    }
    else {
        $RequestedOutputDirectory
    }
    $legacyExecutable = Join-Path $outputDirectory "Grimoire.exe"
    $brandedExecutable = Join-Path $outputDirectory "Grimoire Exodus.exe"
    if (-not (Test-Path -LiteralPath $legacyExecutable)) {
        throw "The build completed without producing $legacyExecutable."
    }
    $updaterExecutable = Join-Path $outputDirectory "Grimoire.Updater.exe"
    if (-not (Test-Path -LiteralPath $updaterExecutable)) {
        throw "The build completed without producing $updaterExecutable."
    }

    $pairs = @(
        @($legacyExecutable, $brandedExecutable),
        @("$legacyExecutable.config", "$brandedExecutable.config"),
        @((Join-Path $outputDirectory "Grimoire.pdb"), (Join-Path $outputDirectory "Grimoire Exodus.pdb"))
    )
    foreach ($pair in $pairs) {
        $source = $pair[0]
        $destination = $pair[1]
        if (Test-Path -LiteralPath $source) {
            if (Test-Path -LiteralPath $destination) {
                Remove-Item -LiteralPath $destination -Force
            }
            Move-Item -LiteralPath $source -Destination $destination
        }
    }

    return $brandedExecutable
}

function Invoke-ExodusBuild([string]$BuildConfiguration, [string]$Verbosity = "minimal", [string]$RequestedOutputDirectory) {
    Get-BundledFlashRuntime | Out-Null
    Get-BundledRuffleRuntime | Out-Null
    if ($Architecture -ne 'x86') {
        Get-BundledFlashRuntime64
        & (Join-Path $script:RootDirectory 'native-runtime/Build-NativeRuntime.ps1') | ForEach-Object { Write-Host $_ }
    }
    Assert-FileHash $script:DesktopSwfPath $script:DesktopSwfHash "Desktop Flash Player bootstrap"
    $msbuild = Get-MSBuildPath
    Invoke-NuGetRestore $msbuild
    $configurations = if ($BuildConfiguration -eq "All") { @("Debug", "Release") } else { @($BuildConfiguration) }
    $outputs = @()
    $resolvedOutputDirectory = if ([string]::IsNullOrWhiteSpace($RequestedOutputDirectory)) {
        $null
    }
    elseif ([IO.Path]::IsPathRooted($RequestedOutputDirectory)) {
        [IO.Path]::GetFullPath($RequestedOutputDirectory)
    }
    else {
        [IO.Path]::GetFullPath((Join-Path $script:RootDirectory $RequestedOutputDirectory))
    }

    foreach ($configurationName in $configurations) {
        Write-Host "Building $configurationName..." -ForegroundColor Cyan
        $defaultOutputDirectory = Get-DefaultBuildOutputDirectory $configurationName
        $buildOutputDirectory = $resolvedOutputDirectory
        $stagingDirectory = $null
        if ([string]::IsNullOrWhiteSpace($resolvedOutputDirectory)) {
            Assert-DefaultBuildOutputAvailable $defaultOutputDirectory
            $stagingDirectory = Join-Path $script:RootDirectory "app\obj\exodus-build\$configurationName-$([Guid]::NewGuid().ToString('N'))"
            New-Item -ItemType Directory -Path $stagingDirectory -Force | Out-Null
            $buildOutputDirectory = $stagingDirectory
        }

        $msbuildArguments = @($script:SolutionPath, "/p:Configuration=$configurationName", "/p:Platform=Any CPU", "/m", "/v:$Verbosity")
        if (-not [string]::IsNullOrWhiteSpace($buildOutputDirectory)) {
            $msbuildArguments += "/p:OutputPath=$buildOutputDirectory"
        }

        try {
            if ($Architecture -eq 'x64') {
                Build-Native64Output $configurationName $buildOutputDirectory $msbuild
            } else {
            & $msbuild @msbuildArguments |
                ForEach-Object { Write-Host $_ }
            if ($LASTEXITCODE -ne 0) {
                throw "$configurationName build failed with exit code $LASTEXITCODE."
            }

            }
            $builtExecutable = if ($Architecture -eq 'x64') { Join-Path $buildOutputDirectory 'Grimoire Exodus.exe' } else { Complete-BrandedOutput $configurationName $buildOutputDirectory }
            if ($Architecture -eq 'Unified') {
                Build-Native64Output $configurationName (Join-Path $buildOutputDirectory 'x64') $msbuild
            }
            Assert-CompleteBuildOutput $buildOutputDirectory
            if ($null -ne $stagingDirectory) {
                Publish-DefaultBuildOutput $stagingDirectory $defaultOutputDirectory
                $publishedExecutable = Join-Path $defaultOutputDirectory (Split-Path -Leaf $builtExecutable)
                Write-Host "Built: $publishedExecutable" -ForegroundColor Green
                $outputs += $publishedExecutable
                $stagingDirectory = $null
            }
            else {
                Write-Host "Built: $builtExecutable" -ForegroundColor Green
                $outputs += $builtExecutable
            }
        }
        finally {
            if ($null -ne $stagingDirectory -and (Test-Path -LiteralPath $stagingDirectory)) {
                Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
            }
        }
    }
    return $outputs
}

function Get-ExodusProductVersion {
    $assemblyInfo = Get-Content -LiteralPath $script:AssemblyInfoPath -Raw
    $match = [regex]::Match($assemblyInfo, 'AssemblyFileVersion\("(?<version>\d+\.\d+\.\d+)\.\d+"\)')
    if (-not $match.Success) {
        throw "Could not read a four-part AssemblyFileVersion from $($script:AssemblyInfoPath)."
    }
    return $match.Groups["version"].Value
}

function Get-WixToolset {
    $toolDirectory = Join-Path $script:RootDirectory ".tools\wix314"
    $heat = Join-Path $toolDirectory "heat.exe"
    $candle = Join-Path $toolDirectory "candle.exe"
    $light = Join-Path $toolDirectory "light.exe"
    if ((Test-Path -LiteralPath $heat) -and (Test-Path -LiteralPath $candle) -and (Test-Path -LiteralPath $light)) {
        return $toolDirectory
    }

    $cacheDirectory = Join-Path $script:RootDirectory ".tools\cache"
    $archive = Join-Path $cacheDirectory "wix314-binaries.zip"
    if (Test-Path -LiteralPath $archive) {
        try {
            Assert-FileHash $archive $script:WixArchiveHash "WiX Toolset archive"
        }
        catch {
            Remove-Item -LiteralPath $archive -Force
        }
    }
    if (-not (Test-Path -LiteralPath $archive)) {
        Invoke-VerifiedDownload $script:WixUrl $archive $script:WixArchiveHash "WiX Toolset 3.14.1"
    }

    if (Test-Path -LiteralPath $toolDirectory) {
        Remove-Item -LiteralPath $toolDirectory -Recurse -Force
    }
    New-Item -ItemType Directory -Path $toolDirectory -Force | Out-Null
    Expand-Archive -LiteralPath $archive -DestinationPath $toolDirectory -Force

    foreach ($tool in @($heat, $candle, $light)) {
        if (-not (Test-Path -LiteralPath $tool)) {
            throw "The WiX Toolset archive did not contain $tool."
        }
    }
    return $toolDirectory
}

function Add-OfficialPluginPayload([string]$StageDirectory) {
    $msbuild = Get-MSBuildPath
    $plugins = [ordered]@{
        "OfficialControlCenter" = "Grimoire.Official.ControlCenter.dll"
        "OfficialMcp" = "Grimoire.Official.Mcp.dll"
    }
    $destination = Join-Path $StageDirectory "OfficialPlugins"
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    foreach ($name in $plugins.Keys) {
        $project = Join-Path $script:RootDirectory "examples\plugins\$name\$name.csproj"
        $output = Join-Path $script:RootDirectory "installer\obj\official-plugins\$name"
        $arguments = @($project, "/p:Configuration=Release", "/p:Platform=AnyCPU",
            "/p:OutputPath=$output\", "/p:AppendTargetFrameworkToOutputPath=false", "/p:DebugType=none", "/p:DebugSymbols=false", "/v:minimal")
        if (-not $NoRestore) { $arguments += "/restore" }
        Write-Host "Building official plugin: $name" -ForegroundColor Cyan
        & $msbuild @arguments | ForEach-Object { Write-Host $_ }
        if ($LASTEXITCODE -ne 0) { throw "Official plugin build failed: $name" }
        $library = Join-Path $output $plugins[$name]
        if (-not (Test-Path -LiteralPath $library -PathType Leaf)) { throw "Official plugin output is missing: $name" }
        # Only the entry DLL ships here. The client supplies the SDK/dependencies.
        Copy-Item -LiteralPath $library -Destination $destination
    }
    foreach ($guide in @("README.md", "MCP-SETUP.md", "SDK-REFERENCE.md")) {
        Copy-Item -LiteralPath (Join-Path $script:RootDirectory "docs\official-plugins\$guide") -Destination $destination
    }
}

function New-InstallerStage([string]$SourceDirectory, [string]$StageDirectory) {
    $expectedStage = [IO.Path]::GetFullPath((Join-Path $script:RootDirectory "installer\obj\stage"))
    if (-not [string]::Equals([IO.Path]::GetFullPath($StageDirectory), $expectedStage, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Installer staging must use the repository-owned installer/obj/stage directory."
    }
    Assert-DefaultBuildOutputAvailable $StageDirectory
    if (Test-Path -LiteralPath $StageDirectory) {
        Remove-Item -LiteralPath $StageDirectory -Recurse -Force
    }
    New-Item -ItemType Directory -Path $StageDirectory -Force | Out-Null

    $runtimeExtensions = @(".exe", ".dll", ".config", ".cfg", ".swf", ".ocx")
    Get-ChildItem -LiteralPath $SourceDirectory -File |
        Where-Object { $runtimeExtensions -contains $_.Extension.ToLowerInvariant() } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $StageDirectory }

    $resources = Join-Path $SourceDirectory "Resources"
    if (Test-Path -LiteralPath $resources) {
        Copy-Item -LiteralPath $resources -Destination $StageDirectory -Recurse
    }
    foreach ($runtimeDirectoryName in @("Ruffle", "runtimes", "ThirdParty")) {
        $runtimeDirectory = Join-Path $SourceDirectory $runtimeDirectoryName
        if (-not (Test-Path -LiteralPath $runtimeDirectory)) {
            throw "Release output is missing required runtime directory: $runtimeDirectoryName"
        }
        Copy-Item -LiteralPath $runtimeDirectory -Destination $StageDirectory -Recurse
    }
    # Stage only runtime content from the x64 build, excluding compiler symbols.
    $nativeSource = Join-Path $SourceDirectory 'x64'
    $nativeStage = Join-Path $StageDirectory 'x64'
    New-Item -ItemType Directory -Force -Path $nativeStage | Out-Null
    Get-ChildItem -LiteralPath $nativeSource -File |
        Where-Object { $runtimeExtensions -contains $_.Extension.ToLowerInvariant() } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $nativeStage }
    foreach ($directory in @('Resources','Ruffle','RuffleNative','runtimes','ThirdParty','Bot')) {
        Copy-Item -LiteralPath (Join-Path $nativeSource $directory) -Destination $nativeStage -Recurse
    }
    $communityBots = Join-Path $SourceDirectory "Bot"
    if (-not (Test-Path -LiteralPath $communityBots)) {
        throw "Release output is missing the bundled Community Bot directory."
    }
    Copy-Item -LiteralPath $communityBots -Destination $StageDirectory -Recurse
    Copy-Item -LiteralPath (Join-Path $script:RootDirectory "LICENSE") -Destination $StageDirectory
    Copy-Item -LiteralPath (Join-Path $script:RootDirectory "README.md") -Destination $StageDirectory
    Add-OfficialPluginPayload $StageDirectory
    Copy-Item -LiteralPath (Join-Path $StageDirectory 'OfficialPlugins') -Destination (Join-Path $StageDirectory 'x64') -Recurse
    $releaseNotes = Get-Content -LiteralPath (Join-Path $script:RootDirectory "docs\releases\v$(Get-ExodusProductVersion).md") -Raw
    $releaseNotes = $releaseNotes.Replace('(../sdk-1.2.md)', '(OfficialPlugins/SDK-REFERENCE.md)').Replace('(../official-mcp.md)', '(OfficialPlugins/MCP-SETUP.md)').Replace('(../official-plugins/README.md)', '(OfficialPlugins/README.md)')
    [IO.File]::WriteAllText((Join-Path $StageDirectory "RELEASE-NOTES.md"), $releaseNotes, [Text.UTF8Encoding]::new($false))
    $sdkXml = Join-Path $SourceDirectory "Grimoire.PluginSdk.xml"
    if (Test-Path -LiteralPath $sdkXml) { Copy-Item -LiteralPath $sdkXml -Destination $StageDirectory }

    foreach ($requiredFile in @("Grimoire Exodus.exe", "Grimoire.Updater.exe", "Flash.ocx", "grimoire-exodus.swf")) {
        if (-not (Test-Path -LiteralPath (Join-Path $StageDirectory $requiredFile))) {
            throw "Installer staging is missing required file: $requiredFile"
        }
    }
    foreach ($requiredRuntimeFile in @(
        "Microsoft.Web.WebView2.Core.dll",
        "Microsoft.Web.WebView2.WinForms.dll",
        "Ruffle\ruffle.js",
        "Ruffle\core.ruffle.16d61072ac7fdc4d5013.js",
        "Ruffle\core.ruffle.994eeef0a471a88cd0e3.js",
        "Ruffle\172de42e6619eac8f371.wasm",
        "Ruffle\878d548199cddef07035.wasm",
        "Ruffle\LICENSE_MIT",
        "Ruffle\LICENSE_APACHE",
        "ThirdParty\WebView2.LICENSE.txt",
        "ThirdParty\WebView2.NOTICE.txt",
        "runtimes\win-x86\native\WebView2Loader.dll",
        "Resources\Ruffle\index.html")) {
        if (-not (Test-Path -LiteralPath (Join-Path $StageDirectory $requiredRuntimeFile))) {
            throw "Installer staging is missing required Ruffle file: $requiredRuntimeFile"
        }
    }
}

function New-ExodusInstaller {
    if ($Architecture -ne "Unified") { throw "Installer builds always use Unified architecture." }
    $isolatedBuildDirectory = [IO.Path]::GetFullPath((Join-Path $script:RootDirectory "installer\obj\build"))
    $objectRoot = [IO.Path]::GetFullPath((Join-Path $script:RootDirectory "installer\obj")).TrimEnd('\') + '\'
    if (-not $isolatedBuildDirectory.StartsWith($objectRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Installer build output must remain inside installer/obj."
    }
    Assert-DefaultBuildOutputAvailable $isolatedBuildDirectory
    if (Test-Path -LiteralPath $isolatedBuildDirectory) {
        Remove-Item -LiteralPath $isolatedBuildDirectory -Recurse -Force
    }
    New-Item -ItemType Directory -Path $isolatedBuildDirectory -Force | Out-Null
    $executable = Invoke-ExodusBuild "Release" "minimal" $isolatedBuildDirectory | Select-Object -Last 1
    $sourceDirectory = Split-Path -Parent $executable
    $productVersion = Get-ExodusProductVersion
    $wixDirectory = Get-WixToolset

    $objectDirectory = Join-Path $script:RootDirectory "installer\obj"
    $stageDirectory = Join-Path $objectDirectory "stage"
    New-InstallerStage $sourceDirectory $stageDirectory

    $harvestSource = Join-Path $objectDirectory "ApplicationFiles.wxs"
    $productSource = Join-Path $script:RootDirectory "installer\Product.wxs"
    $productObject = Join-Path $objectDirectory "Product.wixobj"
    $harvestObject = Join-Path $objectDirectory "ApplicationFiles.wixobj"
    New-Item -ItemType Directory -Path $objectDirectory -Force | Out-Null

    Write-Host "Harvesting installer payload..." -ForegroundColor Cyan
    & (Join-Path $wixDirectory "heat.exe") dir $stageDirectory -nologo -ag -cg ApplicationFiles -dr INSTALLFOLDER -srd -sfrag -sreg -scom -var var.SourceDir -out $harvestSource
    if ($LASTEXITCODE -ne 0) {
        throw "WiX heat failed with exit code $LASTEXITCODE."
    }

    # The single x86 MSI installs the x64 runtime subtree only on 64-bit Windows.
    [xml]$harvest = Get-Content -LiteralPath $harvestSource -Raw
    $namespace = New-Object Xml.XmlNamespaceManager($harvest.NameTable)
    $namespace.AddNamespace('w', 'http://schemas.microsoft.com/wix/2006/wi')
    foreach ($component in $harvest.SelectNodes('//w:Component[w:File[contains(@Source, "\x64\")]]', $namespace)) {
        $condition = $harvest.CreateElement('Condition', 'http://schemas.microsoft.com/wix/2006/wi')
        $condition.InnerText = 'VersionNT64'
        [void]$component.PrependChild($condition)
    }
    $harvest.Save($harvestSource)

    foreach ($file in @('x64/Grimoire Exodus.exe','x64/Flash.ocx','x64/RuffleNative/exodus_ruffle.dll','x64/RuffleNative/runtime.json','x64/RuffleNative/LICENSE-GPL-3.0.txt','x64/RuffleNative/NOTICE.md')) {
        if (!(Test-Path -LiteralPath (Join-Path $stageDirectory $file))) { throw 'The unified installer is missing an architecture-specific runtime component.' }
    }

    Write-Host "Compiling installer..." -ForegroundColor Cyan
    $definitions = @("-dSourceDir=$stageDirectory", "-dProductVersion=$productVersion", "-dProjectDir=$($script:RootDirectory)")
    & (Join-Path $wixDirectory "candle.exe") -nologo -ext WixNetFxExtension -ext WixUtilExtension @definitions -out $productObject $productSource
    if ($LASTEXITCODE -ne 0) {
        throw "WiX candle failed while compiling Product.wxs (exit code $LASTEXITCODE)."
    }
    & (Join-Path $wixDirectory "candle.exe") -nologo @definitions -out $harvestObject $harvestSource
    if ($LASTEXITCODE -ne 0) {
        throw "WiX candle failed while compiling the application payload (exit code $LASTEXITCODE)."
    }

    $distDirectory = Join-Path $script:RootDirectory "dist"
    New-Item -ItemType Directory -Path $distDirectory -Force | Out-Null
    $installerPath = Join-Path $distDirectory "Grimoire-Exodus-Setup-$productVersion.msi"
    $installerPdb = Join-Path $objectDirectory "Grimoire-Exodus-Setup-$productVersion.wixpdb"
    $light = Join-Path $wixDirectory "light.exe"
    $lightArguments = @(
        "-nologo",
        "-ext", "WixNetFxExtension",
        "-ext", "WixUIExtension",
        "-ext", "WixUtilExtension",
        "-cultures:en-us",
        "-pdbout", $installerPdb,
        "-out", $installerPath,
        $productObject,
        $harvestObject
    )
    & $light @lightArguments
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "WiX ICE validation was unavailable (exit code $LASTEXITCODE). Retrying the same link with ICE validation suppressed."
        if (Test-Path -LiteralPath $installerPath) {
            Remove-Item -LiteralPath $installerPath -Force
        }
        if (Test-Path -LiteralPath $installerPdb) {
            Remove-Item -LiteralPath $installerPdb -Force
        }
        & $light -sval @lightArguments
    }
    if ($LASTEXITCODE -ne 0) {
        throw "WiX light failed with exit code $LASTEXITCODE."
    }
    if (-not (Test-Path -LiteralPath $installerPath)) {
        throw "WiX completed without producing $installerPath."
    }

    $portablePath = Join-Path $distDirectory "Grimoire-Exodus-Portable-$productVersion.zip"
    Compress-Archive -Path (Join-Path $stageDirectory "*") -DestinationPath $portablePath -CompressionLevel Optimal -Force
    Write-Host "Installer: $installerPath" -ForegroundColor Green
    Write-Host "Portable: $portablePath" -ForegroundColor Green
    return $installerPath
}

function Update-ExodusVersion([string]$VersionPart) {
    $assemblyInfo = Get-Content -LiteralPath $script:AssemblyInfoPath -Raw
    $match = [regex]::Match($assemblyInfo, 'AssemblyVersion\("(?<version>\d+\.\d+\.\d+\.\d+)"\)')
    if (-not $match.Success) {
        throw "Could not find a four-part AssemblyVersion in $($script:AssemblyInfoPath)."
    }

    $parts = @($match.Groups["version"].Value.Split('.') | ForEach-Object { [int]$_ })
    $index = @{ major = 0; minor = 1; patch = 2; revision = 3 }[$VersionPart]
    $parts[$index]++
    for ($position = $index + 1; $position -lt $parts.Count; $position++) {
        $parts[$position] = 0
    }
    $newVersion = $parts -join "."
    $displayVersion = if ($parts[3] -eq 0) { $parts[0..2] -join "." } else { $newVersion }

    $assemblyInfo = [regex]::Replace($assemblyInfo, 'AssemblyVersion\("\d+\.\d+\.\d+\.\d+"\)', "AssemblyVersion(`"$newVersion`")")
    $assemblyInfo = [regex]::Replace($assemblyInfo, 'AssemblyFileVersion\("\d+\.\d+\.\d+\.\d+"\)', "AssemblyFileVersion(`"$newVersion`")")
    $assemblyInfo = [regex]::Replace($assemblyInfo, 'AssemblyInformationalVersion\("\d+\.\d+\.\d+(?:\.\d+)?[^"]*"\)', { param($match) 'AssemblyInformationalVersion("' + $displayVersion + '")' })
    Set-Content -LiteralPath $script:AssemblyInfoPath -Value $assemblyInfo -Encoding UTF8 -NoNewline

    $updaterAssemblyInfo = Get-Content -LiteralPath $script:UpdaterAssemblyInfoPath -Raw
    $updaterAssemblyInfo = [regex]::Replace($updaterAssemblyInfo, 'AssemblyVersion\("\d+\.\d+\.\d+\.\d+"\)', "AssemblyVersion(`"$newVersion`")")
    $updaterAssemblyInfo = [regex]::Replace($updaterAssemblyInfo, 'AssemblyFileVersion\("\d+\.\d+\.\d+\.\d+"\)', "AssemblyFileVersion(`"$newVersion`")")
    $updaterAssemblyInfo = [regex]::Replace($updaterAssemblyInfo, 'AssemblyInformationalVersion\("\d+\.\d+\.\d+(?:\.\d+)?[^"]*"\)', { param($match) 'AssemblyInformationalVersion("' + $displayVersion + '")' })
    Set-Content -LiteralPath $script:UpdaterAssemblyInfoPath -Value $updaterAssemblyInfo -Encoding UTF8 -NoNewline

    $project = Get-Content -LiteralPath $script:ProjectPath -Raw
    if ($project -notmatch '<ApplicationVersion>\d+\.\d+\.\d+\.\d+</ApplicationVersion>') {
        throw "Could not find a four-part ApplicationVersion in $($script:ProjectPath)."
    }
    $project = [regex]::Replace(
        $project,
        '<ApplicationVersion>\d+\.\d+\.\d+\.\d+</ApplicationVersion>',
        "<ApplicationVersion>$newVersion</ApplicationVersion>")
    Set-Content -LiteralPath $script:ProjectPath -Value $project -Encoding UTF8 -NoNewline

    $manifest = Get-Content -LiteralPath $script:ManifestPath -Raw
    $applicationIdentityPattern = '(?s)(?<prefix><assemblyIdentity\b(?=[^>]*\bname="Grimoire\.Exodus")[^>]*\bversion=")\d+\.\d+\.\d+\.\d+(?<suffix>")'
    if ([regex]::Matches($manifest, $applicationIdentityPattern).Count -ne 1) {
        throw "Could not find exactly one Grimoire.Exodus assembly version in $($script:ManifestPath)."
    }
    $manifestReplacement = '${prefix}' + $newVersion + '${suffix}'
    $manifest = [regex]::Replace($manifest, $applicationIdentityPattern, $manifestReplacement)
    Set-Content -LiteralPath $script:ManifestPath -Value $manifest -Encoding UTF8 -NoNewline

    $program = Get-Content -LiteralPath $script:ProgramPath -Raw
    $today = Get-Date -Format "yyyy-MM-dd"
    $program = [regex]::Replace($program, 'versionDate\s*=\s*"[^"]+"', "versionDate = `"$today`"")
    Set-Content -LiteralPath $script:ProgramPath -Value $program -Encoding UTF8 -NoNewline
    Write-Host "Version updated to $newVersion ($today)." -ForegroundColor Green
}

function New-ExodusAppImage([string]$RequestedOutputDirectory, [string]$PackageFormat = "appimage") {
    $wsl = Get-Command wsl.exe -ErrorAction SilentlyContinue
    if (-not $wsl) {
        throw "WSL is required to build Linux packages on Windows."
    }

    # Keep Linux packaging separate from active Windows builds and clients.
    $payloadDirectory = Join-Path $script:RootDirectory ".tools\linux-package-payload"
    Invoke-ExodusBuild "Release" "minimal" $payloadDirectory | Out-Null
    $destination = if ([string]::IsNullOrWhiteSpace($RequestedOutputDirectory)) {
        Join-Path $script:RootDirectory "dist"
    }
    elseif ([IO.Path]::IsPathRooted($RequestedOutputDirectory)) {
        [IO.Path]::GetFullPath($RequestedOutputDirectory)
    }
    else {
        [IO.Path]::GetFullPath((Join-Path $script:RootDirectory $RequestedOutputDirectory))
    }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null

    $linuxScript = ([string](& $wsl.Source --exec wslpath -a (Join-Path $script:RootDirectory "linux\build-packages.sh"))).Trim()
    $linuxPayload = ([string](& $wsl.Source --exec wslpath -a $payloadDirectory)).Trim()
    $linuxDestination = ([string](& $wsl.Source --exec wslpath -a $destination)).Trim()
    if ([string]::IsNullOrWhiteSpace($linuxScript) -or
        [string]::IsNullOrWhiteSpace($linuxPayload) -or
        [string]::IsNullOrWhiteSpace($linuxDestination)) {
        throw "WSL could not translate the Linux package build paths."
    }

    $version = Get-ExodusProductVersion
    & $wsl.Source --exec bash $linuxScript $linuxPayload $version $linuxDestination $PackageFormat
    if ($LASTEXITCODE -ne 0) {
        throw "The Linux package build failed in WSL with exit code $LASTEXITCODE."
    }
}

function New-PluginWorkspace([string]$PluginName, [string]$RequestedOutputDirectory) {
    $safeName = [regex]::Replace($PluginName, '[^A-Za-z0-9_.-]', '')
    if ([string]::IsNullOrWhiteSpace($safeName)) {
        throw "The plugin name must contain at least one letter or number."
    }
    $namespaceName = [regex]::Replace($safeName, '[^A-Za-z0-9_]', '')
    if ($namespaceName -match '^\d') {
        $namespaceName = "Plugin$namespaceName"
    }

    $destination = if ([string]::IsNullOrWhiteSpace($RequestedOutputDirectory)) {
        Join-Path $script:RootDirectory "plugin-workspaces\$safeName"
    } elseif ([IO.Path]::IsPathRooted($RequestedOutputDirectory)) {
        $RequestedOutputDirectory
    } else {
        Join-Path $script:RootDirectory $RequestedOutputDirectory
    }
    $destination = [IO.Path]::GetFullPath($destination)
    if (Test-Path -LiteralPath $destination) {
        throw "The plugin workspace already exists: $destination"
    }

    $debugDirectory = Join-Path $script:RootDirectory "app\bin\Debug"
    if (-not (Test-Path -LiteralPath (Join-Path $debugDirectory "Grimoire.PluginSdk.dll"))) {
        $debugDirectory = Join-Path $script:RootDirectory "app\bin\Release"
    }
    if (-not (Test-Path -LiteralPath (Join-Path $debugDirectory "Grimoire.PluginSdk.dll"))) {
        throw "Build the Debug or Release client before creating a plugin workspace."
    }
    $grimoireReference = [Security.SecurityElement]::Escape((Join-Path $debugDirectory "Grimoire Exodus.exe"))
    $darkUiReference = [Security.SecurityElement]::Escape((Join-Path $debugDirectory "DarkUI.dll"))
    $sdkReference = [Security.SecurityElement]::Escape((Join-Path $debugDirectory "Grimoire.PluginSdk.dll"))

    New-Item -ItemType Directory -Path $destination | Out-Null
    $projectContents = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net48</TargetFramework>
    <LangVersion>7.3</LangVersion>
    <OutputType>Library</OutputType>
    <AssemblyName>$safeName</AssemblyName>
    <RootNamespace>$namespaceName</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Grimoire.PluginSdk">
      <HintPath>$sdkReference</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="System.Windows.Forms" />
    <Reference Include="System.Drawing" />
    <Reference Include="Grimoire">
      <HintPath>$grimoireReference</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="DarkUI">
      <HintPath>$darkUiReference</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
"@
    Set-Content -LiteralPath (Join-Path $destination "$safeName.csproj") -Value $projectContents -Encoding UTF8

    $sourceContents = @"
using System.Threading;
using System.Threading.Tasks;
using Grimoire.PluginSdk;

namespace $namespaceName
{
    [PluginEntry]
    public sealed class Plugin : PluginBase
    {
        public override string Name => "$safeName";
        public override string Author => "Your name";
        public override string Description => "$safeName plugin for Grimoire Exodus.";

        public override async Task RunAsync(CancellationToken token)
        {
            var bot = await Context.Bot.GetSnapshotAsync();
            Context.Log(bot.Name + ": " + bot.CommandCount + " commands");
        }

        public override Task TestAsync(CancellationToken token)
        {
            if (!Context.IsTestMode) throw new System.InvalidOperationException("Expected test mode.");
            Context.Log("SDK context is available.");
            return Task.CompletedTask;
        }
    }
}
"@
    Set-Content -LiteralPath (Join-Path $destination "Plugin.cs") -Value $sourceContents -Encoding UTF8

    $readmeContents = @"
# $safeName

Plugin workspace generated by the Grimoire Exodus developer CLI.

1. Run ``.\exodus.ps1 build -Configuration Debug`` from the repository root.
2. Build this project.
3. Copy ``bin\Debug\net48\$safeName.dll`` into the Grimoire Exodus Plugins folder.
4. See ``docs/plugin-development.md`` for SDK APIs, lifecycle, self-tests and cancellation.
"@
    Set-Content -LiteralPath (Join-Path $destination "README.md") -Value $readmeContents -Encoding UTF8
    Write-Host "Plugin workspace created: $destination" -ForegroundColor Green
}

if ($MyInvocation.InvocationName -ne '.') {
    switch ($Command) {
        "build" {
            Show-ExodusBanner
            Invoke-ExodusBuild $Configuration "minimal" $OutputDirectory | Out-Null
        }
        "dev" {
            Show-ExodusBanner
            $executable = Invoke-ExodusBuild "Debug" "detailed" $OutputDirectory | Select-Object -Last 1
            Write-Host "Launching development client..." -ForegroundColor Cyan
            Start-Process -FilePath $executable -WorkingDirectory (Split-Path -Parent $executable)
        }
        "runtime" {
            Show-ExodusBanner
            Get-BundledFlashRuntime | Out-Null
            Get-BundledRuffleRuntime | Out-Null
        }
        "installer" {
            Show-ExodusBanner
            New-ExodusInstaller | Out-Null
        }
        "appimage" {
            Show-ExodusBanner
            New-ExodusAppImage $OutputDirectory
        }
        "linux" {
            Show-ExodusBanner
            New-ExodusAppImage $OutputDirectory "all"
        }
        "version" {
            Show-ExodusBanner
            Update-ExodusVersion $Part
        }
        "plugin" {
            Show-ExodusBanner
            New-PluginWorkspace $Name $OutputDirectory
        }
        "man" { Show-ExodusManual }
        default { Show-ExodusHelp }
    }
}
