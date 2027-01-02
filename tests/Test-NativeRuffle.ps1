[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Debug',
    [string]$OutputDirectory,
    [string]$BaselineDirectory,
    [string]$NativeBaselineDirectory,
    [switch]$Measure,
    [switch]$FaultInjection,
    [ValidateRange(0,1800)][int]$MultiClientSeconds=0,
    [int]$SoakSeconds=120
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory=Join-Path $root "app/bin/$Configuration/x64" }
$output=[IO.Path]::GetFullPath($OutputDirectory)
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$compiler=(& $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1)
if (!$compiler) { throw 'The native runtime tests require the Windows C# toolchain.' }
$relativeTestRoot='app/obj/native-runtime-tests/'+[Guid]::NewGuid().ToString('N')
$testRoot=Join-Path $root $relativeTestRoot
New-Item -ItemType Directory -Force -Path $testRoot | Out-Null
& (Join-Path $root 'game-client/Build-DesktopSwf.ps1') -EntryPoint tests/fixtures/HotStateFixture.as -OutputPath ($relativeTestRoot+'/hot-state.swf')
& (Join-Path $root 'game-client/Build-DesktopSwf.ps1') -EntryPoint tests/fixtures/NativeRuntimeFixture.as -OutputPath ($relativeTestRoot+'/performance.swf')
$hotFixture=Join-Path $testRoot 'hot-state.swf'
$performanceFixture=Join-Path $testRoot 'performance.swf'

function Compile-Probe([string]$Directory,[string]$Source,[string]$Platform,[string]$Name) {
    $references=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xml.Linq.dll','System.Web.dll')
    $references+=@('Grimoire Exodus.exe','Newtonsoft.Json.dll','AxInterop.ShockwaveFlashObjects.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll') | ForEach-Object {Join-Path $Directory $_}
    $probe=Join-Path $Directory 'Grimoire.dll'
    if (Test-Path -LiteralPath $probe) { throw 'An existing assembly probe will not be overwritten.' }
    Copy-Item -LiteralPath (Join-Path $Directory 'Grimoire Exodus.exe') -Destination $probe
    $arguments=$references|ForEach-Object {'/reference:'+$_}
    $executable=Join-Path $Directory ($Name+'.exe')
    $manifest=if($Platform -eq 'x64'){Join-Path $root 'app/obj/native-manifests/Grimoire.x64.manifest'}else{Join-Path $root 'app/Grimoire.manifest'}
    & $compiler /nologo /target:exe /langversion:7.3 "/platform:$Platform" $arguments "/win32manifest:$manifest" "/out:$executable" (Join-Path $PSScriptRoot $Source)
    if($LASTEXITCODE){throw 'Compiling a native runtime test probe failed.'}
    return $executable
}
function Run-Probe([string]$Executable,[string[]]$Arguments) {
    & $Executable @Arguments
    if($LASTEXITCODE){throw 'A native runtime test probe failed.'}
}
# Isolate all test executables and failure mutations from live application payloads.
$native=Join-Path $testRoot 'native'
New-Item -ItemType Directory -Path $native | Out-Null
Get-ChildItem -LiteralPath $output -Force | Copy-Item -Destination $native -Recurse
$lifecycle=Compile-Probe $native 'NativeRuntimeLifecycleSmoke.cs' 'x64' 'NativeLifecycle'
Run-Probe $lifecycle @($hotFixture)
$previousInlineDrop=$env:WGPU_INLINE_ENCODER_DROP
try {
    # Overflow in the bounded cleanup queue uses this existing inline-release
    # path. Exercise it with real GPU objects and independent native sessions.
    $env:WGPU_INLINE_ENCODER_DROP='1'
    Run-Probe $lifecycle @($hotFixture)
}
finally { $env:WGPU_INLINE_ENCODER_DROP=$previousInlineDrop }
Remove-Item -LiteralPath (Join-Path $native 'Grimoire.dll')
$hot=Compile-Probe $native 'HotStateBridgeSmoke.cs' 'x64' 'HotStateNative'
Run-Probe $hot @($hotFixture,'Native')
Run-Probe $hot @($hotFixture,'Flash')

if($FaultInjection) {
    $faults=Join-Path $testRoot 'faults'
    New-Item -ItemType Directory -Path $faults | Out-Null
    Get-ChildItem -LiteralPath $output -Force | Copy-Item -Destination $faults -Recurse
    & (Join-Path $root 'native-runtime/Build-NativeRuntime.ps1') -OutputDirectory (Join-Path $faults 'RuffleNative') -IncludeTestHooks
    $faultProbe=Compile-Probe $faults 'NativeRuntimeLifecycleSmoke.cs' 'x64' 'NativeFaultIsolation'
    Run-Probe $faultProbe @($hotFixture,'Faults')
}

$failure=Join-Path $testRoot 'unavailable'
New-Item -ItemType Directory -Path $failure | Out-Null
Get-ChildItem -LiteralPath $native -File | Copy-Item -Destination $failure
Run-Probe (Join-Path $failure 'NativeLifecycle.exe') @('unavailable')
Copy-Item -LiteralPath (Join-Path $native 'RuffleNative') -Destination $failure -Recurse
$invalidDll=Join-Path $failure 'RuffleNative/exodus_ruffle.dll'
Add-Content -LiteralPath $invalidDll -Value 'invalid'
Run-Probe (Join-Path $failure 'NativeLifecycle.exe') @('unavailable')
Copy-Item -LiteralPath (Join-Path $root 'app/Runtime/Flash/Flash.ocx') -Destination $invalidDll -Force
$catalogPath=Join-Path $failure 'RuffleNative/runtime.json'
$catalog=Get-Content -LiteralPath $catalogPath -Raw | ConvertFrom-Json
$catalog.sha256=(Get-FileHash -LiteralPath $invalidDll -Algorithm SHA256).Hash
$catalog|ConvertTo-Json|Set-Content -LiteralPath $catalogPath -Encoding UTF8
Run-Probe (Join-Path $failure 'NativeLifecycle.exe') @('unavailable')

$x86Source=Split-Path -Parent $output
if(Test-Path -LiteralPath (Join-Path $x86Source 'Grimoire Exodus.exe')) {
    $x86=Join-Path $testRoot 'x86'
    New-Item -ItemType Directory -Path $x86 | Out-Null
    Get-ChildItem -LiteralPath $x86Source -File | Copy-Item -Destination $x86
    if(Test-Path -LiteralPath (Join-Path $x86 'Grimoire.dll')) { Remove-Item -LiteralPath (Join-Path $x86 'Grimoire.dll') }
    $x86Probe=Compile-Probe $x86 'NativeRuntimeLifecycleSmoke.cs' 'x86' 'NativeUnavailable'
    Run-Probe $x86Probe @('unavailable')
}

if($Measure) {
    if(!$BaselineDirectory -and !$NativeBaselineDirectory){throw 'A preserved baseline build is required for honest before/after measurements.'}
    if($BaselineDirectory -and $NativeBaselineDirectory){throw 'Choose one web or native baseline directory.'}
    $baseline=Join-Path $testRoot 'baseline'
    New-Item -ItemType Directory -Path $baseline | Out-Null
    $baselineSource=if($NativeBaselineDirectory){$NativeBaselineDirectory}else{$BaselineDirectory}
    Get-ChildItem -LiteralPath $baselineSource -Force | Copy-Item -Destination $baseline -Recurse
    if(Test-Path -LiteralPath (Join-Path $baseline 'Grimoire.dll')){Remove-Item -LiteralPath (Join-Path $baseline 'Grimoire.dll')}
    $baselinePlatform=if($NativeBaselineDirectory){'x64'}else{'x86'}
    $baselineEngine=if($NativeBaselineDirectory){'Native'}else{'Web'}
    $baselineProbe=Compile-Probe $baseline 'RuntimePerformanceSmoke.cs' $baselinePlatform 'RuntimePerformance'
    Remove-Item -LiteralPath (Join-Path $native 'Grimoire.dll')
    $nativeProbe=Compile-Probe $native 'RuntimePerformanceSmoke.cs' 'x64' 'RuntimePerformance'
    Run-Probe $baselineProbe @($performanceFixture,$baselineEngine,(Join-Path $testRoot 'baseline.json'),$SoakSeconds.ToString())
    Run-Probe $nativeProbe @($performanceFixture,'Native',(Join-Path $testRoot 'native.json'),$SoakSeconds.ToString())
    Write-Output ('Measurement artifacts: '+$testRoot.Substring($root.Length+1))
}
if($MultiClientSeconds -gt 0) {
    if(!$Measure) {
        Remove-Item -LiteralPath (Join-Path $native 'Grimoire.dll')
        $nativeProbe=Compile-Probe $native 'RuntimePerformanceSmoke.cs' 'x64' 'RuntimePerformance'
    }
    Run-Probe $nativeProbe @($performanceFixture,'NativeMulti',(Join-Path $testRoot 'multi-client.json'),$MultiClientSeconds.ToString())
    Write-Output ('Stress artifacts: '+$testRoot.Substring($root.Length+1))
}
Write-Output 'PASS: native runtime lifecycle, real compiled SWF, legacy statements, x64 Flash, and missing-runtime behavior.'
