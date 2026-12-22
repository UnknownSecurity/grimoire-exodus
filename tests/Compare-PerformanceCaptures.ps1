[CmdletBinding(DefaultParameterSetName = 'FlashRuffle')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'FlashRuffle')][string]$FlashReport,
    [Parameter(Mandatory = $true, ParameterSetName = 'FlashRuffle')][string]$RuffleReport,
    [Parameter(Mandatory = $true, ParameterSetName = 'RufflePair')][string]$BaselineReport,
    [Parameter(Mandatory = $true, ParameterSetName = 'RufflePair')][string]$CandidateReport
)
$ErrorActionPreference = 'Stop'
function Read-Capture([string]$Path, [string]$Engine) {
    $file = Get-Item -LiteralPath $Path
    if ($file.Length -gt 262144) { throw 'The capture exceeds the bounded report size.' }
    $report = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    if ($report.schemaVersion -ne 1 -or $report.metadata.engine -ne $Engine -or -not $report.metrics) {
        throw 'The capture schema or expected engine does not match.'
    }
    return $report
}
function Value($Report, [string]$Metric, [string]$Field) {
    $value = $Report.metrics.$Metric.$Field
    if ($null -eq $value) { return 0.0 }
    try { $number = [double]$value } catch { throw 'The capture contains an invalid numeric aggregate.' }
    if ([double]::IsNaN($number) -or [double]::IsInfinity($number) -or $number -lt 0) { throw 'The capture contains an invalid numeric aggregate.' }
    return $number
}
function Summary($Report, [string]$Engine) {
    $seconds = [double]$Report.elapsedMs / 1000
    if ($seconds -le 0) { $seconds = 1 }
    $frames = Value $Report StageUpdateIntervalMs count
    $bridgeCalls = Value $Report BridgeRoundTripMs count
    [pscustomobject]@{
        Engine = $Engine
        RufflePackage = $(if ($Report.metadata.rufflePackage -cin @('0.7.1','0.8.0')) { $Report.metadata.rufflePackage } else { $null })
        PublicAssetCache = $(if ($Report.metadata.publicAssetCache -cin @('disabled','client-memory-experiment')) { $Report.metadata.publicAssetCache } else { $null })
        AssetCacheHits = Value $Report AssetCacheHits sum
        AssetCacheSavedMiB = (Value $Report AssetCacheSavedBytes sum) / 1MB
        AssetFirstByteP95BucketUpperMs = $(if ($null -eq $Report.metrics.AssetFirstByteMs.p95UpperBound) { $null } else { Value $Report AssetFirstByteMs p95UpperBound })
        NotificationMode = $(if ($Report.metadata.notificationMode -cin @('batched-host-object-v1','direct-host-object','unnegotiated')) { $Report.metadata.notificationMode } else { $null })
        OutboundHostCallsPerSecond = ((Value $Report HostMessageUtf16Chars count) + (Value $Report NotificationBatchAdmissionMs count)) / $seconds
        AdmittedNotificationsPerSecond = ((Value $Report NotificationBatchEntries sum) + (Value $Report NotificationDirectEntries sum)) / $seconds
        RendererRequested = $(if ($Engine -eq 'Ruffle' -and $Report.metadata.requestedRenderer -cin @('automatic','wgpu-webgl','webgpu','webgl','canvas')) { $Report.metadata.requestedRenderer } else { $null })
        RendererObserved = $(if ($Engine -eq 'Ruffle' -and $Report.metadata.selectedRenderer -cin @('wgpu-webgl','webgpu','webgl','canvas')) { $Report.metadata.selectedRenderer } else { $null })
        QualityRequested = $(if ($Engine -eq 'Ruffle' -and $Report.metadata.requestedQuality -cin @('automatic','high','medium','low','best')) { $Report.metadata.requestedQuality } else { $null })
        StageQualityObserved = $(if ($Report.observedStageQualities.Count -eq 1 -and $Report.observedStageQualities[0] -cin @('low','medium','high','best','8x8','16x16','8x8linear','16x16linear')) { $Report.observedStageQualities[0] } else { $null })
        ActualSeconds = [double]$Report.elapsedMs / 1000
        StageUpdateSamples = $frames
        UpdateP95BucketUpperMs = $(if ($null -eq $Report.metrics.StageUpdateIntervalMs.p95UpperBound) { $null } else { Value $Report StageUpdateIntervalMs p95UpperBound })
        UpdateP99BucketUpperMs = $(if ($null -eq $Report.metrics.StageUpdateIntervalMs.p99UpperBound) { $null } else { Value $Report StageUpdateIntervalMs p99UpperBound })
        OverBudgetUpdates = Value $Report StageFramesOverBudget sum
        UpdateStallsOver100Ms = Value $Report StageStallsOver100Ms sum
        BridgeCallsPerSecond = $bridgeCalls / $seconds
        BridgeMeanRoundTripMs = $(if ($bridgeCalls -gt 0) { (Value $Report BridgeRoundTripMs sum) / $bridgeCalls } else { $null })
        CallbackQueuePeak = [double]$Report.callbackQueue.peak
        CallbackOldestObservedMs = [double]$Report.callbackQueue.maxObservedOldestAgeMs
        HostPeakSamplePrivateMiB = (Value $Report HostPrivateBytes max) / 1MB
        BrowserPeakSamplePrivateMiB = (Value $Report BrowserPrivateBytes max) / 1MB
        HostCpuCoreEquivalents = (Value $Report HostCpuMs sum) / ($seconds * 1000)
    }
}
function Conditions($Report) {
    if ($Report.completion -ne 'completed' -or -not $Report.stageSamplesPresent) { return $false }
    foreach ($key in @('applicationVersion','applicationSha256','bootstrapSha256','nativeDpiAtStart','clientCountMin','clientCountMax','packetCaptureEnabled','scenario','requestedWindowSeconds','warmupSeconds')) {
        if ($null -eq $Report.metadata.$key) { return $false }
    }
    if ($Report.metadata.applicationSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or
        $Report.metadata.bootstrapSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or
        $Report.metadata.nativeDpiAtStart -le 0) { return $false }
    if ($Report.metadata.engine -eq 'Ruffle' -and
        ($Report.metadata.rufflePackage -cnotin @('0.7.1','0.8.0') -or
        $Report.metadata.selectedRenderer -cnotin @('wgpu-webgl','webgpu','webgl','canvas') -or
        $Report.metadata.rendererVerification -cne ('ruffle-' + $Report.metadata.rufflePackage + '-startup-announcement'))) { return $false }
    foreach ($metric in @('SceneUnknownBatches','AnimationsOffBatches','HiddenWorldBatches','HiddenAvatarBatches','ForegroundNotVisibleSamples','InvalidProbeBatches')) {
        if ($null -eq $Report.metrics.$metric) { return $false }
        if ((Value $Report $metric sum) -ne 0) { return $false }
    }
    return $Report.scene.minStageCap -gt 0 -and $Report.scene.minStageCap -eq $Report.scene.maxStageCap -and
        $Report.scene.minObservedAvatars -ge 1 -and $Report.metadata.clientCountMin -ge 1 -and
        $Report.metadata.clientCountMin -eq $Report.metadata.clientCountMax -and
        $Report.observedStageQualities.Count -eq 1 -and $Report.metadata.gameViewportWidthMin -gt 0 -and
        $Report.metadata.gameViewportHeightMin -gt 0 -and
        $Report.metadata.gameViewportWidthMin -eq $Report.metadata.gameViewportWidthMax -and
        $Report.metadata.gameViewportHeightMin -eq $Report.metadata.gameViewportHeightMax
}
$rufflePair = $PSCmdlet.ParameterSetName -eq 'RufflePair'
$flash = if ($rufflePair) { Read-Capture $BaselineReport Ruffle } else { Read-Capture $FlashReport FlashActiveX }
$ruffle = if ($rufflePair) { Read-Capture $CandidateReport Ruffle } else { Read-Capture $RuffleReport Ruffle }
$match = (Conditions $flash) -and (Conditions $ruffle)
foreach ($key in @('applicationVersion','applicationSha256','bootstrapSha256','nativeDpiAtStart','gameViewportWidthMin','gameViewportWidthMax','gameViewportHeightMin','gameViewportHeightMax','clientCountMin','clientCountMax','packetCaptureEnabled','scenario','requestedWindowSeconds','warmupSeconds')) {
    if ($flash.metadata.$key -ne $ruffle.metadata.$key) { $match = $false }
}
if ($rufflePair) {
    foreach ($key in @('host','rufflePackage','webView2Version')) {
        if (-not $flash.metadata.$key -or $flash.metadata.$key -ne $ruffle.metadata.$key) { $match = $false }
    }
}
if (-not $flash.gameVersion -or $flash.gameVersion -ne $ruffle.gameVersion -or
    $flash.scene.minStageCap -ne $ruffle.scene.minStageCap -or
    $flash.scene.minObservedAvatars -ne $ruffle.scene.minObservedAvatars -or
    $flash.scene.maxObservedAvatars -ne $ruffle.scene.maxObservedAvatars -or
    ($flash.observedStageQualities -join ',') -ne ($ruffle.observedStageQualities -join ',')) { $match = $false }
if ($flash.elapsedMs -le 0 -or $ruffle.elapsedMs -le 0 -or
    [Math]::Abs($flash.elapsedMs - $ruffle.elapsedMs) -gt .05 * [Math]::Min($flash.elapsedMs, $ruffle.elapsedMs)) { $match = $false }
$result = [ordered]@{
    ReportedConditionsMatch = $match
    Interpretation = 'Update cadence and host overhead only; no rendered-FPS, GPU or input-latency conclusion. Verify equal scenes and repeated-run variation.'
}
if ($rufflePair) {
    $result.Baseline = Summary $flash Ruffle
    $result.Candidate = Summary $ruffle Ruffle
} else {
    $result.Flash = Summary $flash FlashActiveX
    $result.Ruffle = Summary $ruffle Ruffle
}
[pscustomobject]$result
