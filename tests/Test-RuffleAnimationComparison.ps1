[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$directory=Join-Path $root ('app/obj/animation-comparison-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory|Out-Null
$catalog=Get-Content -LiteralPath (Join-Path $root 'app/Runtime/RufflePackages.json') -Raw|ConvertFrom-Json
$compare=Join-Path $PSScriptRoot 'Compare-RuffleRuntimeAnimations.ps1'
try {
    $paths=@(); $histogram=@(0)*1002; $histogram[16]=300; $histogram[17]=300
    foreach($version in @('0.7.1','0.8.0')) {
        $package=$catalog.packages|Where-Object{$_.version -eq $version}
        foreach($run in 1..3) {
            $fixture=@{schemaVersion=1;fixture='synthetic-vector-skills-v1';engine='Ruffle';visibility='offscreen-native-fixture';
                fixtureSha256=('1'*64);integrationSha256=('2'*64);harnessSourceSha256=('3'*64);runtimeVersion=$version;
                runtimeCommit=$package.commit;runtimeArchiveSha256=$package.archiveSha256;renderer='wgpu-webgl';webView2Version='synthetic';
                width=944;height=581;warmupSeconds=5;requestedSeconds=10;actualMs=10000;p50UpperMs=16;p95UpperMs=17;p99UpperMs=17;
                hostCpuMs=100;browserCpuMs=1000;browserCpuSamplesMissing=0;hostPrivateBytesAtEnd=100000;gc0=0;gc1=0;gc2=0;
                privatePayload='private-animation-input-marker';
                scene=@{protocol=1;scenario='synthetic-vector-skills-v1';avatars=48;skills=96;animationsOn=$true;playersVisible=$true;
                    stageCap=60;stageQuality='high';samples=600;histogram=$histogram;elapsedMs=10000}}
            $path=Join-Path $directory "$version-$run.json"
            $fixture|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $path -Encoding UTF8; $paths+=$path
        }
    }
    $result=& $compare -Reports $paths
    if(-not $result.ReportedConditionsMatch -or $result.PromotionRecommended -or $result.Results.Count -ne 2 -or
        ($result|ConvertTo-Json -Depth 8) -match 'private-animation-input-marker'){throw 'Animation comparison parity, promotion gate or privacy failed.'}
    foreach($case in @('scene','pin','integration','histogram','cpu','renderer','overflow','numeric','empty','fractional','clock','profiling','ablation')) {
        $changed=$fixture|ConvertTo-Json -Depth 8|ConvertFrom-Json
        switch($case) {
            scene {$changed.scene.animationsOn=$false}
            pin {$changed.runtimeArchiveSha256=('0'*64)}
            integration {$changed.integrationSha256=('0'*64)}
            histogram {$changed.scene.samples=1}
            cpu {$changed.browserCpuSamplesMissing=1}
            renderer {$changed.renderer='private-renderer-marker'}
            overflow {$changed.scene.histogram[1001]=600;$changed.scene.histogram[16]=0;$changed.scene.histogram[17]=0}
            numeric {$changed.browserCpuMs='NaN'}
            empty {$changed.scene.avatars=0}
            fractional {$changed.scene.histogram[16]=299.5;$changed.scene.histogram[17]=300.5}
            clock {$changed.scene.elapsedMs=0}
            profiling {$changed|Add-Member profiling @{protocol=1;kind='cdp'}}
            ablation {$changed.scene|Add-Member profileMode 'no-filters'}
        }
        $changed|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $paths[-1] -Encoding UTF8
        $rejected=$false
        try{$null=& $compare -Reports $paths}catch{$rejected=$true}
        if(-not $rejected){throw "Animation comparison accepted invalid $case conditions."}
    }
    Write-Output 'PASS: pinned animation comparison gates scene/build/runtime parity, bounded histograms, CPU completeness and privacy; promotion remains manual.'
} finally {
    $boundary=[IO.Path]::GetFullPath((Join-Path $root 'app/obj')).TrimEnd('\')+'\'
    if(-not [IO.Path]::GetFullPath($directory).StartsWith($boundary,[StringComparison]::OrdinalIgnoreCase)){throw 'Comparison fixture escaped repository output.'}
    if(Test-Path -LiteralPath $directory){Remove-Item -LiteralPath $directory -Recurse -Force}
}
