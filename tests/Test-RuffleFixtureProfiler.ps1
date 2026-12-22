[CmdletBinding()]
param([ValidateSet('Debug','Release')][string]$Configuration='Debug',[string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$output=if([string]::IsNullOrWhiteSpace($OutputDirectory)){Join-Path $root "app/bin/$Configuration"}elseif([IO.Path]::IsPathRooted($OutputDirectory)){[IO.Path]::GetFullPath($OutputDirectory)}else{[IO.Path]::GetFullPath((Join-Path $root $OutputDirectory))}
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$installation=& $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath|Select-Object -First 1
if(-not $installation){throw 'Visual Studio Roslyn is required for profiler validation.'}
$compiler=Join-Path $installation 'MSBuild/Current/Bin/Roslyn/csc.exe'
$exe=Join-Path $output "RuffleFixtureProfilerSmoke-$PID.exe"
$references=@('System.dll','System.Core.dll','System.Windows.Forms.dll',(Join-Path $output 'Grimoire Exodus.exe'),(Join-Path $output 'Microsoft.Web.WebView2.Core.dll'),(Join-Path $output 'Newtonsoft.Json.dll'))
try {
    $arguments=@($references|ForEach-Object{'/reference:'+$_})
    & $compiler /nologo /langversion:7.3 /target:exe /platform:x86 $arguments "/out:$exe" (Join-Path $PSScriptRoot 'RuffleFixtureProfiler.cs') (Join-Path $PSScriptRoot 'RuffleFixtureProfilerSmoke.cs')
    if($LASTEXITCODE -ne 0){throw 'Compiling the profiler contract checks failed.'}
    & $exe
    if($LASTEXITCODE -ne 0){throw 'Profiler contract checks failed.'}
} finally {if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe -Force}}
