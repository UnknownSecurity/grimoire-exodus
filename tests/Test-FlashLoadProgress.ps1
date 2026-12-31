[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [switch]$ShowFlash,

    [string]$SwfPath,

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
$source = Join-Path $PSScriptRoot "FlashLoadProgressSmoke.cs"
$manifest = Join-Path $rootDirectory "app\Grimoire.manifest"
$swf = if ([string]::IsNullOrWhiteSpace($SwfPath)) {
    Join-Path $outputDirectory "grimoire-exodus.swf"
}
else {
    (Resolve-Path -LiteralPath $SwfPath).Path
}
$smokeExecutable = Join-Path $outputDirectory "FlashLoadProgressSmoke.exe"
$axInterop = Join-Path $outputDirectory "AxInterop.ShockwaveFlashObjects.dll"
$interop = Join-Path $outputDirectory "Interop.ShockwaveFlashObjects.dll"
$client = Join-Path $outputDirectory "Grimoire Exodus.exe"
$clientProbe = Join-Path $outputDirectory "Grimoire.dll"

foreach ($requiredPath in @($compiler, $source, $manifest, $swf, $client, (Join-Path $outputDirectory 'Newtonsoft.Json.dll'), $axInterop, $interop, (Join-Path $outputDirectory "Flash.ocx"))) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required Flash load-progress input was not found: $requiredPath"
    }
}

if (Test-Path -LiteralPath $clientProbe) { throw 'The smoke test will not overwrite an existing assembly probe.' }
try {
    Copy-Item -LiteralPath $client -Destination $clientProbe
    & $compiler /nologo /target:exe /platform:x86 /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.Linq.dll /reference:System.Web.Extensions.dll "/reference:$(Join-Path $outputDirectory 'Newtonsoft.Json.dll')" "/reference:$client" "/reference:$axInterop" "/reference:$interop" "/win32manifest:$manifest" "/out:$smokeExecutable" $source
    if ($LASTEXITCODE -ne 0) {
        throw "Compiling the Flash load-progress smoke test failed with exit code $LASTEXITCODE."
    }

    if ($ShowFlash) {
        & $smokeExecutable $swf --visible
    }
    else {
        & $smokeExecutable $swf
    }
    if ($LASTEXITCODE -ne 0) {
        throw "Flash load-progress smoke test failed with exit code $LASTEXITCODE."
    }
}
finally {
    if (Test-Path -LiteralPath $clientProbe) { Remove-Item -LiteralPath $clientProbe -Force }
    if (Test-Path -LiteralPath $smokeExecutable) {
        Remove-Item -LiteralPath $smokeExecutable -Force
    }
}
