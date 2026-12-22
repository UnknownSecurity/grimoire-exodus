[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Debug',
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [Parameter(Mandatory = $true)][string]$ReportPath,
    [ValidateSet('Ruffle','FlashActiveX')][string]$Engine = 'Ruffle',
    [ValidateRange(1,100)][int]$Avatars = 48,
    [ValidateRange(1,200)][int]$Skills = 96,
    [ValidateRange(2,60)][int]$Seconds = 10,
    [ValidateRange(1,30)][int]$WarmupSeconds = 5,
    [string]$SwfPath,
    [ValidateSet('full','script-only','static-render','no-filters','no-masks','normal-blend','allocation-pressure')][string]$ProfileMode='full',
    [ValidateSet('none','timing','cdp')][string]$ProfileKind='none',
    [ValidateRange(0,512)][int]$AllocationObjects=64
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
function In-RepositoryOutput([string]$Path) {
    $value=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($Path)){$Path}else{Join-Path $root $Path}))
    $boundary=[IO.Path]::GetFullPath((Join-Path $root 'app/obj')).TrimEnd('\')+'\'
    if(-not $value.StartsWith($boundary,[StringComparison]::OrdinalIgnoreCase)){throw 'Animation captures must stay under app/obj.'}
    $ancestor=$value
    while($ancestor -and $ancestor.Length -ge $boundary.TrimEnd('\').Length) {
        if((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor).Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Animation paths must not traverse links.'}
        $ancestor=Split-Path -Parent $ancestor
    }
    return $value
}
$output=In-RepositoryOutput $OutputDirectory
$report=In-RepositoryOutput $ReportPath
if(Test-Path -LiteralPath $report){throw 'An animation report already exists; choose a new report path.'}
New-Item -ItemType Directory -Force (Split-Path $report)|Out-Null
if([string]::IsNullOrWhiteSpace($SwfPath)) {
    $swf=Join-Path $output 'ruffle-animation-fixture.swf'
    & (Join-Path $root 'game-client/Build-DesktopSwf.ps1') -EntryPoint tests/fixtures/RuffleAnimationFixture.as -OutputPath $swf
} else { $swf=In-RepositoryOutput $SwfPath }
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$installation=& $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath | Select-Object -First 1
if(-not $installation){throw 'Visual Studio Roslyn is required for the animation smoke.'}
$compiler=Join-Path $installation 'MSBuild/Current/Bin/Roslyn/csc.exe'
$client=Join-Path $output 'Grimoire Exodus.exe'
$probe=Join-Path $output 'Grimoire.dll'
$executable=Join-Path $output "RuffleAnimationSmoke-$PID.exe"
if(Test-Path -LiteralPath $probe){throw 'The animation smoke will not overwrite an assembly probe.'}
$references=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll', $client,
    (Join-Path $output 'Newtonsoft.Json.dll'),(Join-Path $output 'AxInterop.ShockwaveFlashObjects.dll'),
    (Join-Path $output 'Interop.ShockwaveFlashObjects.dll'),(Join-Path $output 'Microsoft.Web.WebView2.Core.dll'),(Join-Path $output 'Microsoft.Web.WebView2.WinForms.dll'))
Copy-Item -LiteralPath $client -Destination $probe
try {
    $arguments=@($references|ForEach-Object{'/reference:'+$_})
    & $compiler /nologo /langversion:7.3 /target:exe /platform:x86 $arguments "/win32manifest:$(Join-Path $root 'app/Grimoire.manifest')" "/out:$executable" (Join-Path $PSScriptRoot 'RuffleAnimationSmoke.cs') (Join-Path $PSScriptRoot 'RuffleFixtureProfiler.cs')
    if($LASTEXITCODE -ne 0){throw 'Compiling the animation smoke failed.'}
    $sourceBytes=[IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'RuffleAnimationSmoke.cs'))+[IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'RuffleFixtureProfiler.cs'))
    $algorithm=[Security.Cryptography.SHA256]::Create()
    try { $sourceHash=[BitConverter]::ToString($algorithm.ComputeHash($sourceBytes)).Replace('-','') } finally { $algorithm.Dispose() }
    & $executable $swf $Engine $report $Avatars $Skills $Seconds $WarmupSeconds $sourceHash $ProfileMode $ProfileKind $AllocationObjects
    if($LASTEXITCODE -ne 0){throw 'The synthetic animation capture failed.'}
} finally {
    foreach($path in @($probe,$executable)){if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}}
}
