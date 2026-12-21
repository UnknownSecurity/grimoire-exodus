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
$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
$compiler = $null
if (Test-Path -LiteralPath $vswhere) {
    $visualStudio = (& $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath | Select-Object -First 1)
    if (-not [string]::IsNullOrWhiteSpace($visualStudio)) {
        $roslynCompiler = Join-Path $visualStudio "MSBuild\Current\Bin\Roslyn\csc.exe"
        if (Test-Path -LiteralPath $roslynCompiler) {
            $compiler = $roslynCompiler
        }
    }
}
if ([string]::IsNullOrWhiteSpace($compiler)) {
    throw "A Visual Studio Roslyn compiler is required for the async game UI test."
}
$source = Join-Path $PSScriptRoot "AsyncGameUiSmoke.cs"
$queueSource = Join-Path $rootDirectory "app\Grimoire.Clients\RuffleInvocationQueue.cs"
$client = Join-Path $outputDirectory "Grimoire Exodus.exe"
$clientProbe = Join-Path $outputDirectory "Grimoire.dll"
$smokeExecutable = Join-Path $outputDirectory "AsyncGameUiSmoke-$PID.exe"
$axInterop = Join-Path $outputDirectory "AxInterop.ShockwaveFlashObjects.dll"
$interop = Join-Path $outputDirectory "Interop.ShockwaveFlashObjects.dll"

foreach ($requiredPath in @($compiler, $source, $queueSource, $client, $axInterop, $interop, (Join-Path $outputDirectory 'Newtonsoft.Json.dll'))) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required Async game UI smoke-test input was not found: $requiredPath"
    }
}

if (Test-Path -LiteralPath $clientProbe) {
    throw "The smoke test will not overwrite the existing assembly probe: $clientProbe"
}

Copy-Item -LiteralPath $client -Destination $clientProbe
try {
    & $compiler /nologo /target:exe /platform:x86 /langversion:7.3 /reference:System.Windows.Forms.dll /reference:System.Core.dll "/reference:$(Join-Path $outputDirectory 'Newtonsoft.Json.dll')" "/reference:$client" "/reference:$axInterop" "/reference:$interop" "/out:$smokeExecutable" $source $queueSource
    if ($LASTEXITCODE -ne 0) {
        throw "Compiling the Async game UI smoke test failed with exit code $LASTEXITCODE."
    }

    & $smokeExecutable
    if ($LASTEXITCODE -ne 0) {
        throw "Async game UI smoke test failed with exit code $LASTEXITCODE."
    }
}
finally {
    foreach ($temporaryPath in @($smokeExecutable, $clientProbe)) {
        if (Test-Path -LiteralPath $temporaryPath) {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
}
