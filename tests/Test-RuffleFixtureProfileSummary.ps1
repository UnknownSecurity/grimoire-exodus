[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$directory=Join-Path $root ('app/obj/profile-summary-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory|Out-Null
$catalog=Get-Content -LiteralPath (Join-Path $root 'app/Runtime/RufflePackages.json') -Raw|ConvertFrom-Json
$package=$catalog.packages|Where-Object{$_.version -eq '0.7.1'}
$summarize=Join-Path $PSScriptRoot 'Summarize-RuffleFixtureProfiles.ps1'
try {
    $fixture=@{schemaVersion=1;engine='Ruffle';fixture='synthetic-vector-skills-v1';visibility='offscreen-native-fixture';renderer='wgpu-webgl';
        fixtureSha256=('1'*64);harnessSourceSha256=('2'*64);integrationSha256=('3'*64);runtimeVersion='0.7.1';runtimeCommit=$package.commit;
        runtimeArchiveSha256=$package.archiveSha256;webView2Version='synthetic';width=944;height=581;warmupSeconds=4;requestedSeconds=6;actualMs=6000;
        browserCpuMs=1000;browserCpuSamplesMissing=0;p95UpperMs=20;p99UpperMs=30;privatePayload='private-fixture-marker';
        scene=@{profileMode='full';stageCap=60;stageQuality='high';playersVisible=$true;animationsOn=$true;diagnosticsEnabled=$true;
            avatars=48;skills=96;samples=360;scriptUpdates=361;scriptWorkMs=36;scriptWorkMaxMs=1;allocationObjects=0;allocationObjectsPerUpdate=0};
        profiling=@{protocol=1;kind='cdp';mode='full';data=@{protocol=1;traceTruncated=$false;timeEstimate='profile-duration-times-sample-share';
            wasmSha256=$package.files.'172de42e6619eac8f371.wasm';sampleCount=100;sampledWallMs=6000;resolvedWasmSamples=80;unresolvedWasmSamples=0;
            exclusiveStackSamples=@{'render-cpu'=60;'avm2-cpu'=10;'ruffle-arena-collection'=5;'v8-gc'=5;'idle'=20};outOfOrderTimestampDeltas=1;
            topWasmLeafSymbols=@(@{symbol='private-fixture-marker';estimatedMs=10})}}}
    $path=Join-Path $directory 'profile.json'
    $fixture|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $path -Encoding UTF8
    $result=& $summarize -Reports @($path)
    if($result.Results[0].RenderStackBusyPercent -ne 75 -or $result.Results[0].ArenaCollectionBusyPercent -ne 6.25 -or
        $result.Results[0].V8GcBusyPercent -ne 6.25 -or ($result|ConvertTo-Json -Depth 8) -match 'private-fixture-marker'){throw 'Profile summary attribution denominator, GC separation or privacy failed.'}
    foreach($case in @('truncated','counts','pin','mode','cpu','bucket','sidecar','budget')){
        $bad=$fixture|ConvertTo-Json -Depth 10|ConvertFrom-Json
        switch($case){truncated{$bad.profiling.data.traceTruncated=$true} counts{$bad.profiling.data.sampleCount=101}
            pin{$bad.profiling.data.wasmSha256=('0'*64)} mode{$bad.scene.playersVisible=$false} cpu{$bad.browserCpuSamplesMissing=1}
            bucket{$bad.profiling.data.exclusiveStackSamples|Add-Member unknown 1}
            sidecar{$bad.profiling.mode='script-only'} budget{$bad.scene.allocationObjectsPerUpdate=256}}
        $bad|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $path -Encoding UTF8
        $failed=$false;try{$null=& $summarize -Reports @($path)}catch{$failed=$true}
        if(-not $failed){throw "Profile summary accepted invalid $case data."}
    }
    Write-Output 'PASS: profile summary separates sampling/GC domains, rejects incomplete/unpinned captures and exports fixed aggregates only.'
} finally {
    $boundary=[IO.Path]::GetFullPath((Join-Path $root 'app/obj')).TrimEnd('\')+'\'
    if(-not [IO.Path]::GetFullPath($directory).StartsWith($boundary,[StringComparison]::OrdinalIgnoreCase)){throw 'Profile summary fixture escaped output.'}
    if(Test-Path -LiteralPath $directory){Remove-Item -LiteralPath $directory -Recurse -Force}
}
