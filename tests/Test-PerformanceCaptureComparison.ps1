[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root ('app\obj\performance-comparison-' + [Guid]::NewGuid().ToString('N'))
$flashPath = Join-Path $output 'flash.json'
$rufflePath = Join-Path $output 'ruffle.json'
try {
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $metrics = @{
        StageUpdateIntervalMs = @{count=100; p95UpperBound=16.667; p99UpperBound=20}
        BridgeRoundTripMs = @{count=10; sum=20}
        HostMessageUtf16Chars = @{count=10; sum=1000}
        NotificationBatchAdmissionMs = @{count=4; sum=2}
        NotificationBatchEntries = @{count=4; sum=100}
        NotificationDirectEntries = @{count=3; sum=3}
        AssetCacheHits = @{count=2; sum=2}
        AssetCacheSavedBytes = @{count=2; sum=1048576}
        AssetFirstByteMs = @{count=2; p95UpperBound=20}
    }
    foreach ($name in @('SceneUnknownBatches','AnimationsOffBatches','HiddenWorldBatches','HiddenAvatarBatches','ForegroundNotVisibleSamples','InvalidProbeBatches')) {
        $metrics[$name] = @{sum=0; count=0}
    }
    $fixture = @{
        schemaVersion=1; completion='completed'; stageSamplesPresent=$true; elapsedMs=120000
        gameVersion='R0055'; observedStageQualities=@('high'); metrics=$metrics
        scene=@{minStageCap=60; maxStageCap=60; minObservedAvatars=5; maxObservedAvatars=5}
        callbackQueue=@{peak=2; maxObservedOldestAgeMs=3}
        privatePayload='private-input-marker'
        metadata=@{
            engine='FlashActiveX'; applicationVersion='1.9.0.0'
            applicationSha256=('0'*64); bootstrapSha256=('1'*64); nativeDpiAtStart=96
            gameViewportWidthMin=960; gameViewportWidthMax=960; gameViewportHeightMin=550; gameViewportHeightMax=550
            clientCountMin=1; clientCountMax=1; packetCaptureEnabled=$false
            scenario='crowded'; warmupSeconds=60; requestedWindowSeconds=120
            requestedRenderer='automatic'; requestedQuality='high'; selectedRenderer='wgpu-webgl'
            rendererVerification='ruffle-0.7.1-startup-announcement'; host='StandaloneWebView2'; rufflePackage='0.7.1'; webView2Version='synthetic'
            notificationMode='batched-host-object-v1'
            publicAssetCache='disabled'
        }
    }
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $flashPath -Encoding UTF8
    $fixture.metadata.engine='Ruffle'
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $rufflePath -Encoding UTF8
    $compare = Join-Path $PSScriptRoot 'Compare-PerformanceCaptures.ps1'
    $result = & $compare -FlashReport $flashPath -RuffleReport $rufflePath
    if (-not $result.ReportedConditionsMatch) { throw 'Equivalent synthetic report conditions did not match.' }
    if ($result.Ruffle.NotificationMode -ne 'batched-host-object-v1' -or
        [Math]::Abs($result.Ruffle.OutboundHostCallsPerSecond - 14.0/120) -gt .000001 -or
        [Math]::Abs($result.Ruffle.AdmittedNotificationsPerSecond - 103.0/120) -gt .000001) { throw 'Batch attempts and admitted-entry rates were conflated.' }
    if (($result | ConvertTo-Json -Depth 8) -match 'private-input-marker') { throw 'The comparison exported an unknown input property.' }
    if ($result.Ruffle.PublicAssetCache -ne 'disabled' -or $result.Ruffle.AssetCacheSavedMiB -ne 1 -or $result.Ruffle.AssetCacheHits -ne 2 -or
        $result.Ruffle.AssetFirstByteP95BucketUpperMs -ne 20) { throw 'Asset cache mode, bytes or first-byte counters were misinterpreted.' }
    $baseline = $fixture | ConvertTo-Json -Depth 12 | ConvertFrom-Json
    $baseline | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $flashPath -Encoding UTF8
    $fixture.metadata.requestedRenderer='canvas'; $fixture.metadata.selectedRenderer='canvas'
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $rufflePath -Encoding UTF8
    $pair = & $compare -BaselineReport $flashPath -CandidateReport $rufflePath
    if (-not $pair.ReportedConditionsMatch -or $pair.Candidate.RendererObserved -ne 'canvas') { throw 'Ruffle renderer A/B comparison failed.' }
    $fixture.metadata.selectedRenderer=$null
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $rufflePath -Encoding UTF8
    if ((& $compare -BaselineReport $flashPath -CandidateReport $rufflePath).ReportedConditionsMatch) { throw 'An unknown backend passed the Ruffle comparison gate.' }
    $fixture.metadata.selectedRenderer='canvas'
    $baseline.metadata.engine='FlashActiveX'
    $baseline | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $flashPath -Encoding UTF8
    $fixture.metrics.AnimationsOffBatches.sum=1
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $rufflePath -Encoding UTF8
    if ((& $compare -FlashReport $flashPath -RuffleReport $rufflePath).ReportedConditionsMatch) { throw 'An animations-off capture passed the comparison gate.' }
    $fixture.metrics.AnimationsOffBatches.sum=0
    $fixture.metadata.rufflePackage='0.8.0'; $fixture.metadata.rendererVerification='ruffle-0.8.0-startup-announcement'
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $rufflePath -Encoding UTF8
    if (-not (& $compare -FlashReport $flashPath -RuffleReport $rufflePath).ReportedConditionsMatch) { throw 'A pinned candidate renderer observation failed the comparison gate.' }
    $fixture.metadata.rendererVerification='ruffle-0.7.1-startup-announcement'
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $rufflePath -Encoding UTF8
    if ((& $compare -FlashReport $flashPath -RuffleReport $rufflePath).ReportedConditionsMatch) { throw 'A renderer observation for another runtime passed the comparison gate.' }
    $fixture.metadata.rufflePackage='0.7.1'
    $fixture.metadata.Remove('applicationSha256')
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $rufflePath -Encoding UTF8
    if ((& $compare -FlashReport $flashPath -RuffleReport $rufflePath).ReportedConditionsMatch) { throw 'A capture missing build identity passed the comparison gate.' }
    'PASS: comparison parity, animations-on gating, missing metadata and privacy.'
}
finally {
    # This unique test-owned directory is contained beneath the repository output.
    $boundary = [IO.Path]::GetFullPath((Join-Path $root 'app\obj')).TrimEnd('\') + '\'
    if (-not [IO.Path]::GetFullPath($output).StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The comparison fixture directory escaped its output boundary.'
    }
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
}
