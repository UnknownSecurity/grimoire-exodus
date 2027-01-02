[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [string]$BotDirectory,
    [string]$OutputDirectory,
    [string[]]$BotFile,
    [ValidateSet('x86','x64')][string]$Platform = 'x86'
)

$ErrorActionPreference = "Stop"
$rootDirectory = Split-Path -Parent $PSScriptRoot
$outputDirectory = if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    Join-Path $rootDirectory "app\bin\$Configuration"
}
else {
    [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) {
        $OutputDirectory
    } else {
        Join-Path $rootDirectory $OutputDirectory
    }))
}
$compiler = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
$source = Join-Path $PSScriptRoot "LegacyGbotCompatibilitySmoke.cs"
$sharedFixtureDirectory = Join-Path $rootDirectory "shared\fixtures\gbot"
$smokeExecutable = Join-Path $outputDirectory "LegacyGbotCompatibilitySmoke.exe"
$legacyAssemblyName = Join-Path $outputDirectory "Grimoire.exe"
$brandedAssemblyName = Join-Path $outputDirectory "Grimoire Exodus.exe"
$grimoireAssembly = if (Test-Path -LiteralPath $legacyAssemblyName) {
    $legacyAssemblyName
}
else {
    $brandedAssemblyName
}
$jsonAssembly = Join-Path $outputDirectory "Newtonsoft.Json.dll"

foreach ($requiredPath in @($compiler, $source, $sharedFixtureDirectory, $grimoireAssembly, $jsonAssembly)) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required legacy-compatibility test input was not found: $requiredPath"
    }
}

& $compiler /nologo /target:exe "/platform:$Platform" "/reference:$grimoireAssembly" "/reference:$jsonAssembly" "/out:$smokeExecutable" $source
if ($LASTEXITCODE -ne 0) {
    throw "Compiling the legacy GBot compatibility test failed with exit code $LASTEXITCODE."
}

$temporaryAssemblyAlias = $false
try {
    if (-not (Test-Path -LiteralPath $legacyAssemblyName)) {
        Copy-Item -LiteralPath $brandedAssemblyName -Destination $legacyAssemblyName
        $temporaryAssemblyAlias = $true
    }

    & $smokeExecutable $sharedFixtureDirectory
    if ($LASTEXITCODE -ne 0) {
        throw "Shared legacy GBot fixture compatibility failed with exit code $LASTEXITCODE."
    }

    if ($BotFile) {
        foreach ($fixture in $BotFile) {
            if (-not (Test-Path -LiteralPath $fixture -PathType Leaf)) {
                throw "A selected GBot compatibility fixture was not found."
            }
            & $smokeExecutable $fixture
            if ($LASTEXITCODE -ne 0) {
                throw "Selected GBot compatibility failed."
            }
        }
    }
    elseif ([string]::IsNullOrWhiteSpace($BotDirectory)) {
        $BotDirectory = Join-Path $rootDirectory "app\Bot"
    }

    if (-not $BotFile) {
        $normalizedBotDirectory = [System.IO.Path]::GetFullPath($BotDirectory)
        $normalizedSharedFixtureDirectory = [System.IO.Path]::GetFullPath($sharedFixtureDirectory)
        $isSharedFixtureDirectory = $normalizedBotDirectory.Equals(
            $normalizedSharedFixtureDirectory,
            [System.StringComparison]::OrdinalIgnoreCase)
        if ((Test-Path -LiteralPath $BotDirectory) -and -not $isSharedFixtureDirectory) {
            & $smokeExecutable $BotDirectory
            if ($LASTEXITCODE -ne 0) {
                throw "Repository GBot compatibility failed with exit code $LASTEXITCODE."
            }
        }
    }
}
finally {
    if (Test-Path -LiteralPath $smokeExecutable) {
        Remove-Item -LiteralPath $smokeExecutable -Force
    }
    if ($temporaryAssemblyAlias -and (Test-Path -LiteralPath $legacyAssemblyName)) {
        Remove-Item -LiteralPath $legacyAssemblyName -Force
    }
}
