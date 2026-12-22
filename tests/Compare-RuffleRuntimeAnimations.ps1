[CmdletBinding()]
param([Parameter(Mandatory = $true)][string[]]$Reports)
$ErrorActionPreference = 'Stop'
if ($Reports.Count -lt 6 -or $Reports.Count -gt 32) { throw 'Use 6 to 32 explicit synthetic animation reports.' }
if (@($Reports | ForEach-Object { (Get-Item -LiteralPath $_).FullName } | Sort-Object -Unique).Count -ne $Reports.Count) {
    throw 'Use a distinct report file for each independent animation run.'
}
$catalog = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) 'app/Runtime/RufflePackages.json') -Raw | ConvertFrom-Json
function Number($Value, [double]$Maximum) {
    if ($null -eq $Value -or $Value -is [bool] -or $Value -is [string]) { throw 'Invalid numeric animation aggregate.' }
    $number = [double]$Value
    if ([double]::IsNaN($number) -or [double]::IsInfinity($number) -or $number -lt 0 -or $number -gt $Maximum) { throw 'Animation aggregate outside bounds.' }
    return $number
}
function Median($Values) {
    $sorted = @($Values | Sort-Object)
    if ($sorted.Count % 2) { return [double]$sorted[[int][Math]::Floor($sorted.Count / 2)] }
    return ([double]$sorted[$sorted.Count / 2 - 1] + [double]$sorted[$sorted.Count / 2]) / 2
}
function Read-Animation([string]$Path) {
    $file = Get-Item -LiteralPath $Path
    if ($file.Length -gt 65536) { throw 'Animation report exceeds its bounded size.' }
    $data = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
    if($null -ne $data.profiling -or ($null -ne $data.scene.profileMode -and $data.scene.profileMode -cne 'full') -or
        $data.scene.diagnosticsEnabled -eq $true){throw 'Profiling/ablation reports require the P3 analysis tools, not the runtime parity comparer.'}
    if ($data.schemaVersion -ne 1 -or $data.fixture -cne 'synthetic-vector-skills-v1' -or $data.scene.protocol -ne 1 -or
        $data.scene.scenario -cne $data.fixture -or $data.visibility -cne 'offscreen-native-fixture' -or
        $data.engine -cnotin @('Ruffle','FlashActiveX') -or $data.scene.animationsOn -cne $true -or $data.scene.playersVisible -cne $true -or
        $data.scene.stageCap -ne 60 -or $data.scene.stageQuality.ToLowerInvariant() -ne 'high') { throw 'Animation report lost required scene conditions.' }
    foreach ($key in @('fixtureSha256','integrationSha256','harnessSourceSha256')) {
        if ($data.$key -cnotmatch '^[A-F0-9]{64}$') { throw 'Animation report lacks a valid build/fixture identity.' }
    }
    if ($data.engine -eq 'Ruffle') {
        $package = @($catalog.packages | Where-Object { $_.version -ceq $data.runtimeVersion })
        if ($package.Count -ne 1 -or $data.runtimeCommit -cne $package[0].commit -or $data.runtimeArchiveSha256 -cne $package[0].archiveSha256 -or
            $data.renderer -cne 'wgpu-webgl' -or -not $data.webView2Version -or (Number $data.browserCpuSamplesMissing 128) -ne 0) { throw 'Animation report has an unverified runtime/backend or incomplete CPU sample.' }
    } elseif ($data.flashOcxSha256 -cne '4E1CAA0B6805E5D4E4F737C4389B8E94E92CA49E7D7AEF17C3773A9D744DCC42') {
        throw 'Animation report does not identify the pinned Flash control.'
    }
    $samples = Number $data.scene.samples 120000
    if ($samples -lt 2 -or $samples -ne [Math]::Floor($samples) -or $data.scene.histogram.Count -ne 1002) { throw 'Animation histogram is incomplete.' }
    $total = 0.0
    foreach ($bin in $data.scene.histogram) {
        $count=Number $bin 120000
        if($count -ne [Math]::Floor($count)){throw 'Animation histogram counts must be integers.'}
        $total += $count
    }
    if ($total -ne $samples) { throw 'Animation histogram sample sum mismatch.' }
    foreach ($entry in @(@('p50UpperMs',.5),@('p95UpperMs',.95),@('p99UpperMs',.99))) {
        $target = [Math]::Ceiling($samples * $entry[1]); $sum = 0; $expected = $null
        for ($i=0; $i -lt 1002; $i++) { $sum += $data.scene.histogram[$i]; if ($sum -ge $target) { if ($i -lt 1001) { $expected=$i }; break } }
        if ($null -eq $expected -or (Number $data.($entry[0]) 1000) -ne $expected) { throw 'Animation percentile is saturated or inconsistent.' }
    }
    foreach ($key in @('hostCpuMs','browserCpuMs','hostPrivateBytesAtEnd','gc0','gc1','gc2')) { $null = Number $data.$key 1099511627776 }
    foreach($entry in @(@($data.scene.avatars,100),@($data.scene.skills,200),@($data.width,4096),@($data.height,4096))) {
        $value=Number $entry[0] $entry[1]
        if($value -lt 1 -or $value -ne [Math]::Floor($value)){throw 'Animation scene counts and dimensions must be positive integers.'}
    }
    if((Number $data.scene.stageCap 1000) -ne 60){throw 'Invalid animation stage cap.'}
    $null=Number $data.warmupSeconds 30; $null=Number $data.requestedSeconds 60
    $actual=Number $data.actualMs 120000
    if ($data.requestedSeconds -lt 2 -or $data.warmupSeconds -lt 1 -or $actual -lt $data.requestedSeconds*900 -or $actual -gt $data.requestedSeconds*1100) {
        throw 'Animation timing window does not match the requested bounded capture.'
    }
    if([Math]::Abs((Number $data.scene.elapsedMs 120000)-$actual) -gt [Math]::Max(250,$actual*.1)){throw 'Animation and native clocks do not cover the same window.'}
    return $data
}
$captures = @($Reports | ForEach-Object { Read-Animation $_ })
$first = $captures[0]
foreach ($capture in $captures) {
    foreach ($key in @('fixtureSha256','integrationSha256','harnessSourceSha256','width','height','warmupSeconds','requestedSeconds')) {
        if ($capture.$key -cne $first.$key) { throw 'Animation runs vary integration, fixture, viewport or capture settings.' }
    }
    foreach ($key in @('avatars','skills','stageCap')) { if ($capture.scene.$key -ne $first.scene.$key) { throw 'Animation scene settings differ.' } }
}
$ruffle = @($captures | Where-Object { $_.engine -eq 'Ruffle' })
if (@($ruffle | Select-Object -ExpandProperty webView2Version -Unique).Count -ne 1) { throw 'Ruffle runs use different browser versions.' }
$groups = @()
foreach ($identity in @('0.7.1','0.8.0','FlashActiveX')) {
    $runs = @($captures | Where-Object { $(if ($_.engine -eq 'Ruffle') { $_.runtimeVersion } else { $_.engine }) -ceq $identity })
    if (-not $runs.Count -and $identity -eq 'FlashActiveX') { continue }
    if ($runs.Count -lt 3) { throw 'Each included runtime needs at least three independent runs.' }
    $groups += [pscustomobject]@{
        Runtime=$identity; Runs=$runs.Count
        MedianP50Ms=Median $runs.p50UpperMs; MedianP95Ms=Median $runs.p95UpperMs; MedianP99Ms=Median $runs.p99UpperMs
        MinP99Ms=($runs.p99UpperMs|Measure-Object -Minimum).Minimum; MaxP99Ms=($runs.p99UpperMs|Measure-Object -Maximum).Maximum
        MedianStageUpdatesPerSecond=Median @($runs|ForEach-Object{$_.scene.samples*1000/$_.actualMs})
        MedianBrowserCpuMsPerStageUpdate=Median @($runs|ForEach-Object{$_.browserCpuMs/$_.scene.samples})
        MedianHostCpuMsPerStageUpdate=Median @($runs|ForEach-Object{$_.hostCpuMs/$_.scene.samples})
    }
}
[pscustomobject]@{
    ReportedConditionsMatch=$true; SceneAvatars=$first.scene.avatars; SceneSkills=$first.scene.skills; Results=$groups
    CandidateP99ChangePercent=100*($groups[1].MedianP99Ms-$groups[0].MedianP99Ms)/[Math]::Max(1,$groups[0].MedianP99Ms)
    PromotionRecommended=$false
    Interpretation='Synthetic offscreen update cadence and CPU per update only. Catch-up updates can produce short intervals. No rendered-FPS/GPU/gameplay conclusion; inspect visual parity and repeat real crowded-room/soak tests before promotion.'
}
