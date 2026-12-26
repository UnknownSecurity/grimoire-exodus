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
} else {
    [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) {
        $OutputDirectory
    } else {
        Join-Path $rootDirectory $OutputDirectory
    }))
}
$compiler = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
$client = Join-Path $outputDirectory "Grimoire Exodus.exe"
$clientProbe = Join-Path $outputDirectory "Grimoire.dll"
$smokeExecutable = Join-Path $outputDirectory "BotReliabilitySmoke.exe"
$references = @("Newtonsoft.Json.dll", "DarkUI.dll", "AxInterop.ShockwaveFlashObjects.dll", "Interop.ShockwaveFlashObjects.dll") |
    ForEach-Object { Join-Path $outputDirectory $_ }

foreach ($requiredPath in @($compiler, $client) + $references) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "A required bot reliability smoke-test input is missing. Build the selected configuration first."
    }
}
if ((Test-Path -LiteralPath $clientProbe) -or (Test-Path -LiteralPath $smokeExecutable)) {
    throw "The smoke test will not overwrite an existing assembly probe or test executable."
}

Copy-Item -LiteralPath $client -Destination $clientProbe
try {
    $compilerArguments = @("/nologo", "/target:exe", "/platform:x86", "/reference:System.Core.dll",
        "/reference:System.Drawing.dll", "/reference:System.Windows.Forms.dll", "/reference:$client", "/out:$smokeExecutable")
    $compilerArguments += $references | ForEach-Object { "/reference:$_" }
    $compilerArguments += Join-Path $PSScriptRoot "BotReliabilitySmoke.cs"
    & $compiler @compilerArguments
    if ($LASTEXITCODE -ne 0) { throw "Compiling the bot reliability smoke test failed." }

    & $smokeExecutable $outputDirectory
    if ($LASTEXITCODE -ne 0) { throw "Bot reliability smoke test failed." }
}
finally {
    foreach ($temporaryPath in @($smokeExecutable, $clientProbe)) {
        if (Test-Path -LiteralPath $temporaryPath) { Remove-Item -LiteralPath $temporaryPath -Force }
    }
}
