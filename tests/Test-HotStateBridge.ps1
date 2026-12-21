[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [string]$SwfPath,
    [string]$OutputDirectory
)

$ErrorActionPreference = "Stop"
$rootDirectory = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SwfPath)) {
    & (Join-Path $rootDirectory 'game-client\Build-DesktopSwf.ps1') -EntryPoint tests/fixtures/HotStateFixture.as -OutputPath app/obj/hot-state-fixture.swf
}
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
$source = Join-Path $PSScriptRoot "HotStateBridgeSmoke.cs"
$client = Join-Path $outputDirectory "Grimoire Exodus.exe"
$clientProbe = Join-Path $outputDirectory "Grimoire.dll"
$smokeExecutable = Join-Path $outputDirectory "HotStateBridgeSmoke-$PID.exe"
$swf = if ([string]::IsNullOrWhiteSpace($SwfPath)) {
    Join-Path $rootDirectory "app\obj\hot-state-fixture.swf"
}
else {
    (Resolve-Path -LiteralPath $SwfPath).Path
}

$references = @(
    "System.dll",
    "System.Drawing.dll",
    "System.Windows.Forms.dll",
    (Join-Path $outputDirectory "Newtonsoft.Json.dll"),
    $client,
    (Join-Path $outputDirectory "AxInterop.ShockwaveFlashObjects.dll"),
    (Join-Path $outputDirectory "Microsoft.Web.WebView2.Core.dll"),
    (Join-Path $outputDirectory "Microsoft.Web.WebView2.WinForms.dll")
)
foreach ($requiredPath in @(
    $compiler,
    $source,
    $client,
    $swf,
    (Join-Path $rootDirectory 'app\Grimoire.manifest'),
    (Join-Path $outputDirectory 'Flash.ocx'),
    (Join-Path $outputDirectory "Ruffle\ruffle.js"),
    (Join-Path $outputDirectory "Resources\Ruffle\index.html")
) + $references | Where-Object { $_ -notmatch '^System\.' }) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required hot-state bridge input was not found: $requiredPath"
    }
}
if (Test-Path -LiteralPath $clientProbe) {
    throw "The smoke test will not overwrite the existing assembly probe: $clientProbe"
}

Copy-Item -LiteralPath $client -Destination $clientProbe
try {
    $referenceArguments = $references | ForEach-Object { "/reference:$_" }
    & $compiler /nologo /target:exe /platform:x86 $referenceArguments "/reference:System.Xml.Linq.dll" "/reference:System.Web.dll" "/win32manifest:$(Join-Path $rootDirectory 'app\Grimoire.manifest')" "/out:$smokeExecutable" $source
    if ($LASTEXITCODE -ne 0) {
        throw "Compiling the hot-state bridge smoke test failed with exit code $LASTEXITCODE."
    }

    Push-Location $outputDirectory
    try {
        foreach ($engine in @('Flash','Ruffle')) {
            & $smokeExecutable $swf $engine
            if ($LASTEXITCODE -ne 0) { throw "The compiled hot-state fixture failed on $engine." }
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
