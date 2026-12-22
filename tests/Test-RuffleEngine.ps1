[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [string]$OutputDirectory
)

$ErrorActionPreference = "Stop"
& (Join-Path $PSScriptRoot 'Test-RuffleRuntimeCatalog.ps1')
& (Join-Path $PSScriptRoot 'Test-RuffleAnimationComparison.ps1')
& (Join-Path $PSScriptRoot 'Test-RuffleFixtureProfileSummary.ps1')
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
$source = Join-Path $PSScriptRoot "RuffleEngineSmoke.cs"
$client = Join-Path $outputDirectory "Grimoire Exodus.exe"
$clientProbe = Join-Path $outputDirectory "Grimoire.dll"
$smokeExecutable = Join-Path $outputDirectory "RuffleEngineSmoke-$PID.exe"
$webViewCore = Join-Path $outputDirectory "Microsoft.Web.WebView2.Core.dll"
& (Join-Path $PSScriptRoot 'Test-RuffleFixtureProfiler.ps1') -Configuration $Configuration -OutputDirectory $outputDirectory

foreach ($requiredPath in @($compiler, $source, $client, $webViewCore, (Join-Path $outputDirectory "Ruffle\ruffle.js"))) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required Ruffle smoke-test input was not found: $requiredPath"
    }
}
if (Test-Path -LiteralPath $clientProbe) {
    throw "The smoke test will not overwrite the existing assembly probe: $clientProbe"
}

Copy-Item -LiteralPath $client -Destination $clientProbe
try {
    & $compiler /nologo /target:exe /platform:x86 "/reference:$client" "/reference:$webViewCore" "/out:$smokeExecutable" $source
    if ($LASTEXITCODE -ne 0) {
        throw "Compiling the Ruffle smoke test failed with exit code $LASTEXITCODE."
    }

    Push-Location $outputDirectory
    try {
        $catalogHash = (Get-FileHash -LiteralPath (Join-Path $rootDirectory 'app\Runtime\RufflePackages.json') -Algorithm SHA256).Hash
        & $smokeExecutable $catalogHash
        if ($LASTEXITCODE -ne 0) {
            throw "Ruffle smoke test failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}
finally {
    foreach ($temporaryPath in @($smokeExecutable, $clientProbe)) {
        if (Test-Path -LiteralPath $temporaryPath) {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
}

& (Join-Path $PSScriptRoot "Test-RuffleBridgeResponsiveness.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-ModernRuffleUiResponsiveness.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-RuffleCombatApproach.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-BootstrapReadiness.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-PerformanceCapture.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-AppPreferences.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-HotStatePolling.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-RuffleNotificationBatching.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-AsyncGameUi.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory

& (Join-Path $PSScriptRoot "Test-RuffleAssets.ps1") `
    -Configuration $Configuration `
    -OutputDirectory $outputDirectory
