[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [string]$OutputDirectory,
    [ValidateSet('x86','x64')][string]$Platform='x86'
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
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$compiler = $null
if (Test-Path -LiteralPath $vswhere) {
    $installation = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath | Select-Object -First 1
    if ($installation) { $compiler = Join-Path $installation 'MSBuild\Current\Bin\Roslyn\csc.exe' }
}
if (-not $compiler -or -not (Test-Path -LiteralPath $compiler)) { throw 'A Visual Studio Roslyn compiler is required for the preference source smoke test.' }
$source = Join-Path $PSScriptRoot "AppPreferencesSmoke.cs"
$client = Join-Path $outputDirectory "Grimoire Exodus.exe"
$smokeExecutable = Join-Path $outputDirectory "AppPreferencesSmoke-$PID.exe"
$json = Join-Path $outputDirectory "Newtonsoft.Json.dll"
$productionSources = @('Grimoire.Utils\AppPreferences.cs', 'Grimoire.Clients\RuffleDiagnosticOptions.cs',
    'Grimoire.Clients\GameEngineKind.cs', 'Grimoire.Botting\Config.cs', 'Grimoire.Utils\AtomicFile.cs') |
    ForEach-Object { Join-Path $rootDirectory ('app\' + $_) }

foreach ($requiredPath in (@($compiler, $source, $client, $json) + $productionSources)) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required app-preferences smoke-test input was not found: $requiredPath"
    }
}
try {
    & $compiler /nologo /langversion:7.3 /target:exe "/platform:$Platform" /reference:System.Core.dll "/reference:$json" "/out:$smokeExecutable" $source $productionSources
    if ($LASTEXITCODE -ne 0) {
        throw "Compiling the app-preferences smoke test failed with exit code $LASTEXITCODE."
    }

    & $smokeExecutable
    if ($LASTEXITCODE -ne 0) {
        throw "App-preferences smoke test failed with exit code $LASTEXITCODE."
    }
}
finally {
    foreach ($temporaryPath in @($smokeExecutable)) {
        if (Test-Path -LiteralPath $temporaryPath) {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
}
