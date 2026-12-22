[CmdletBinding()]
param([Parameter(Mandatory=$true)][string[]]$Reports)
$ErrorActionPreference='Stop'
if($Reports.Count -lt 1 -or $Reports.Count -gt 64){throw 'Use 1 to 64 explicit fixture captures.'}
if(@($Reports|ForEach-Object{(Get-Item -LiteralPath $_).FullName}|Sort-Object -Unique).Count -ne $Reports.Count){throw 'Each capture must use a distinct report.'}
$catalog=Get-Content -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) 'app/Runtime/RufflePackages.json') -Raw|ConvertFrom-Json
$modes=@('full','script-only','static-render','no-filters','no-masks','normal-blend','allocation-pressure')
$buckets=@('avm2-cpu','render-cpu','display-list-cpu','webgl-api-cpu','ruffle-arena-collection','ruffle-arena-other','v8-gc','idle','wasm-unattributed','js-native-unattributed','browser-program-unattributed','js-runtime-glue','host-page-js')
function Number($Value,[double]$Maximum){
    if($null -eq $Value -or $Value -is [string] -or $Value -is [bool]){throw 'Invalid profiling aggregate.'}
    $number=[double]$Value
    if([double]::IsNaN($number) -or [double]::IsInfinity($number) -or $number -lt 0 -or $number -gt $Maximum){throw 'Profiling aggregate outside bounds.'}
    return $number
}
function Median($Values){$a=@($Values|Sort-Object);if(-not $a.Count){return $null};if($a.Count%2){return [double]$a[[int][Math]::Floor($a.Count/2)]};return ([double]$a[$a.Count/2-1]+[double]$a[$a.Count/2])/2}
function Hits($Capture,[string]$Bucket){$v=$Capture.profiling.data.exclusiveStackSamples.$Bucket;if($null -eq $v){return 0};return Number $v 60000}
$captures=@($Reports|ForEach-Object{
    $file=Get-Item -LiteralPath $_;if($file.Length -gt 131072){throw 'Profiling report exceeds its size bound.'}
    $r=Get-Content -LiteralPath $file.FullName -Raw|ConvertFrom-Json
    $mode=if($null -eq $r.scene.profileMode){'full'}else{$r.scene.profileMode}
    $kind=if($null -eq $r.profiling){'none'}else{$r.profiling.kind}
    if($r.schemaVersion -ne 1 -or $r.engine -cne 'Ruffle' -or $r.fixture -cne 'synthetic-vector-skills-v1' -or
        $r.visibility -cne 'offscreen-native-fixture' -or $r.renderer -cne 'wgpu-webgl' -or $mode -cnotin $modes -or
        $kind -cnotin @('none','timing','cdp') -or $r.scene.stageCap -ne 60 -or $r.scene.stageQuality.ToLowerInvariant() -ne 'high') {throw 'Unexpected profiling fixture/backend/mode.'}
    foreach($key in @('fixtureSha256','harnessSourceSha256','integrationSha256')){if($r.$key -cnotmatch '^[A-F0-9]{64}$'){throw 'Missing profiling source identity.'}}
    $package=@($catalog.packages|Where-Object{$_.version -ceq $r.runtimeVersion})
    if($package.Count -ne 1 -or $r.runtimeCommit -cne $package[0].commit -or $r.runtimeArchiveSha256 -cne $package[0].archiveSha256){throw 'Unpinned profiling runtime.'}
    if($r.scene.playersVisible -cne ($mode -ne 'script-only') -or $r.scene.animationsOn -cne ($mode -ne 'static-render') -or
        $r.scene.diagnosticsEnabled -cne ($kind -ne 'none')){throw 'Profiling mode does not match the fixture state.'}
    if($null -ne $r.profiling -and ($r.profiling.protocol -ne 1 -or $r.profiling.mode -cne $mode)){throw 'Profiling sidecar does not match the scene.'}
    $budget=Number $r.scene.allocationObjectsPerUpdate 512
    if($budget -ne [Math]::Floor($budget) -or ($mode -eq 'allocation-pressure' -and $budget -lt 1) -or
        ($mode -ne 'allocation-pressure' -and $budget -ne 0)){throw 'Invalid allocation-pressure budget.'}
    $samples=Number $r.scene.samples 120000; $actual=Number $r.actualMs 120000
    if($samples -lt 2 -or $actual -lt 1000 -or $r.width -le 0 -or $r.height -le 0 -or $r.scene.avatars -lt 1 -or $r.scene.skills -lt 1){throw 'Insufficient profiling scene samples.'}
    $null=Number $r.browserCpuMs 10000000
    if((Number $r.browserCpuSamplesMissing 128) -ne 0){throw 'Browser CPU scope lost a process sample.'}
    if($kind -ne 'none'){
        $updates=Number $r.scene.scriptUpdates 120001
        if($updates -lt 1){throw 'Fixture script diagnostics are missing.'}
        $null=Number $r.scene.scriptWorkMs 120000;$null=Number $r.scene.scriptWorkMaxMs 120000
    }
    if($kind -eq 'cdp'){
        $p=$r.profiling.data
        if($p.protocol -ne 1 -or $p.traceTruncated -cne $false -or $p.timeEstimate -cne 'profile-duration-times-sample-share' -or
            $p.wasmSha256 -cnotin @($package[0].files.PSObject.Properties|Where-Object{$_.Name -like '*.wasm'}|ForEach-Object{$_.Value})){throw 'Incomplete or unidentified browser profile.'}
        $count=Number $p.sampleCount 60000; $null=Number $p.sampledWallMs 120000
        if($count -lt 1 -or $p.resolvedWasmSamples -lt 1){throw 'No resolved Wasm samples were recorded.'}
        $sum=0.0
        foreach($property in $p.exclusiveStackSamples.PSObject.Properties){
            if($property.Name -cnotin $buckets){throw 'Unknown CPU attribution bucket.'}
            $n=Number $property.Value 60000;if($n -ne [Math]::Floor($n)){throw 'CPU hit counts must be integers.'};$sum+=$n
        }
        if($sum -ne $count){throw 'CPU attribution double-counts or loses samples.'}
    }
    $r|Add-Member -NotePropertyName analysisMode -NotePropertyValue $mode
    $r|Add-Member -NotePropertyName analysisKind -NotePropertyValue $kind
    $r
})
$first=$captures[0]
$firstCdp=@($captures|Where-Object{$_.analysisKind -eq 'cdp'}|Select-Object -First 1)
foreach($r in $captures){
    foreach($key in @('fixtureSha256','harnessSourceSha256','integrationSha256','runtimeVersion','runtimeCommit','runtimeArchiveSha256','webView2Version','renderer','width','height','warmupSeconds','requestedSeconds')){
        if($r.$key -cne $first.$key){throw 'Profiles vary build/runtime/browser/viewport/capture settings; summarize controlled matrices separately.'}
    }
    foreach($key in @('avatars','skills')){if($r.scene.$key -ne $first.scene.$key){throw 'Profile scene counts differ.'}}
    if($r.analysisKind -eq 'cdp' -and $r.profiling.data.wasmSha256 -cne $firstCdp[0].profiling.data.wasmSha256){throw 'Profiles use different Wasm modules.'}
    $peer=$captures|Where-Object{$_.analysisMode -eq $r.analysisMode}|Select-Object -First 1
    if($r.scene.allocationObjectsPerUpdate -ne $peer.scene.allocationObjectsPerUpdate){throw 'Allocation-pressure budgets differ.'}
}
$rows=@()
foreach($mode in $modes){foreach($kind in @('none','timing','cdp')){
    $runs=@($captures|Where-Object{$_.analysisMode -eq $mode -and $_.analysisKind -eq $kind});if(-not $runs.Count){continue}
    $row=[ordered]@{Mode=$mode;Instrumentation=$kind;Runs=$runs.Count
        MedianP95UpdateMs=Median $runs.p95UpperMs;MedianP99UpdateMs=Median $runs.p99UpperMs
        MedianUpdatesPerSecond=Median @($runs|ForEach-Object{$_.scene.samples*1000/$_.actualMs})
        MedianBrowserCpuMsPerUpdate=Median @($runs|ForEach-Object{$_.browserCpuMs/$_.scene.samples})
        MedianHandlerMsPerUpdate=$(if($kind -ne 'none'){Median @($runs|ForEach-Object{$_.scene.scriptWorkMs/$_.scene.scriptUpdates})}else{$null})
        MedianAllocatedObjects=$(if($kind -ne 'none'){Median $runs.scene.allocationObjects}else{$null})
    }
    if($kind -eq 'cdp'){
        foreach($entry in @(@('RenderStackBusyPercent',@('render-cpu','display-list-cpu','webgl-api-cpu')),@('Avm2StackBusyPercent',@('avm2-cpu')),
            @('ArenaCollectionBusyPercent',@('ruffle-arena-collection')),@('ArenaOtherBusyPercent',@('ruffle-arena-other')),
            @('V8GcBusyPercent',@('v8-gc')),@('JsGlueBusyPercent',@('js-runtime-glue','host-page-js')),
            @('UnattributedBusyPercent',@('wasm-unattributed','js-native-unattributed','browser-program-unattributed')))){
            $values=@($runs|ForEach-Object{$r=$_;$busy=$r.profiling.data.sampleCount-(Hits $r 'idle');if($busy -le 0){throw 'No non-idle CPU samples.'};$hits=0;foreach($key in $entry[1]){$hits+=Hits $r $key};100*$hits/$busy})
            $row[$entry[0]]=Median $values
        }
        $row.MedianOutOfOrderDeltas=Median $runs.profiling.data.outOfOrderTimestampDeltas
    }
    $rows+=[pscustomobject]$row
}}
[pscustomobject]@{Protocol=1;Runtime=$first.runtimeVersion;Avatars=$first.scene.avatars;Skills=$first.scene.skills;Results=$rows
    Interpretation='Counterfactual fixture modes, not equivalent gameplay. CPU samples estimate main-thread stack residency; trace durations overlap. V8/CLR GC and JS heap are not Ruffle arena pause/live-heap measurements. No hardware-GPU or presented-FPS claim.'}
