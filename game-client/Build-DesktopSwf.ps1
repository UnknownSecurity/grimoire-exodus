[CmdletBinding()]
param(
    [string]$FlexSdkDirectory = '.tools/flex/sdk',
    [string]$OutputPath = 'game-client/grimoire-exodus.swf',
    [string]$EntryPoint = 'game-client/AS3/grimoire/Root.as'
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
if ($EntryPoint -ne 'game-client/AS3/grimoire/Root.as' -and $OutputPath -eq 'game-client/grimoire-exodus.swf') {
    throw 'A custom entry point requires an explicit output path to preserve the runtime bootstrap.'
}
$entry = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($EntryPoint)) { $EntryPoint } else { Join-Path $repository $EntryPoint }))
$sdk = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($FlexSdkDirectory)) { $FlexSdkDirectory } else { Join-Path $repository $FlexSdkDirectory }))
$output = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $repository $OutputPath }))
$compiler = Join-Path $sdk 'lib/mxmlc.jar'
$playerGlobal = Join-Path $sdk 'frameworks/libs/player/32.0/playerglobal.swc'
if (-not (Test-Path -LiteralPath $compiler) -or -not (Test-Path -LiteralPath $playerGlobal)) {
    throw 'Apache Flex 4.16.1 and the Flash Player 32 playerglobal.swc are required; see game-client/README.md.'
}
if ((Get-FileHash -LiteralPath $compiler -Algorithm SHA256).Hash -ne 'CC07D749E376715E650271A9875289E49D94234902FFF5E5FAE287C478C8557B' -or
    (Get-FileHash -LiteralPath $playerGlobal -Algorithm SHA256).Hash -ne '7D4D6168D27603CFB3B750302448E354E0BBC1BDD58F5D101C3DCF6891E9BB65') {
    throw 'The Flash Player compiler inputs do not match the reviewed versions.'
}
$temporary = Join-Path $repository ('app/obj/desktop-swf-' + [Guid]::NewGuid().ToString('N') + '.swf')
New-Item -ItemType Directory -Path (Split-Path -Parent $temporary) -Force | Out-Null
try {
    $compilerArguments = @('-jar', $compiler, "+flexlib=$(Join-Path $sdk 'frameworks')", '-load-config=',
        "-external-library-path=$playerGlobal", "-source-path=$(Join-Path $PSScriptRoot 'AS3')",
        '-optimize=true', '-debug=false', '-target-player=32.0', '-swf-version=43',
        '-default-size=960,550', '-default-frame-rate=30', '-default-background-color=0x000000', '-use-network=true',
        "-output=$temporary", $entry)
    $compilerOutput = & java @compilerArguments 2>&1
    $compilerExitCode = $LASTEXITCODE
    $compilerOutput | ForEach-Object { ([string]$_).Replace($repository + [IO.Path]::DirectorySeparatorChar, '') }
    if ($compilerExitCode -ne 0 -or -not (Test-Path -LiteralPath $temporary)) {
        throw 'Compiling the Flash Player bootstrap failed; the existing artifact was preserved.'
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $output) -Force | Out-Null
    Copy-Item -LiteralPath $temporary -Destination $output -Force
    Write-Output ('Desktop SWF SHA-256: ' + (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash)
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
}
