[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [string]$OutputDirectory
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
$source = Join-Path $PSScriptRoot "LegionnairePreviewSmoke.cs"
$client = Join-Path $outputDirectory "Grimoire Exodus.exe"
$clientProbe = Join-Path $outputDirectory "Grimoire.dll"
$smokeExecutable = Join-Path $outputDirectory "LegionnairePreviewSmoke.exe"
$axInterop = Join-Path $outputDirectory "AxInterop.ShockwaveFlashObjects.dll"
$interop = Join-Path $outputDirectory "Interop.ShockwaveFlashObjects.dll"

foreach ($requiredPath in @($compiler, $source, $client, $axInterop, $interop)) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required Legionnaire smoke-test input was not found: $requiredPath"
    }
}

if (Test-Path -LiteralPath $clientProbe) {
    throw "The smoke test will not overwrite the existing assembly probe: $clientProbe"
}

Copy-Item -LiteralPath $client -Destination $clientProbe
try {
    & $compiler /nologo /target:exe /platform:x86 /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/win32manifest:$(Join-Path $rootDirectory 'app\Grimoire.manifest')" "/reference:$client" "/reference:$axInterop" "/reference:$interop" "/reference:$(Join-Path $outputDirectory 'DarkUI.dll')" "/out:$smokeExecutable" $source
    if ($LASTEXITCODE -ne 0) {
        throw "Compiling the Legionnaire smoke test failed with exit code $LASTEXITCODE."
    }

    $artifactDirectory = Join-Path $rootDirectory ".tools\legionnaire-smoke"
    New-Item -ItemType Directory -Force -Path $artifactDirectory | Out-Null
    & $smokeExecutable (Join-Path $artifactDirectory "official-character-preview.png")
    if ($LASTEXITCODE -ne 0) {
        throw "Legionnaire preview smoke test failed with exit code $LASTEXITCODE."
    }
    & $smokeExecutable (Join-Path $artifactDirectory "official-character-preview-resumed.png") --start-paused
    if ($LASTEXITCODE -ne 0) {
        throw "Paused Legionnaire preview smoke test failed with exit code $LASTEXITCODE."
    }
    & $smokeExecutable (Join-Path $artifactDirectory "official-character-preview-wide.png") --wide
    if ($LASTEXITCODE -ne 0) { throw "Wide Legionnaire preview smoke test failed." }
}
finally {
    foreach ($temporaryPath in @($smokeExecutable, $clientProbe)) {
        if (Test-Path -LiteralPath $temporaryPath) {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
}
