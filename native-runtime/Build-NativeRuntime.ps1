[CmdletBinding()]
param([string]$OutputDirectory, [switch]$IncludeTestHooks)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$commit = '5ded8116bafc31b5a99910ac8c49619f01a913fd'
$source = Join-Path $root '.tools/native-ruffle-source'
$patch = Join-Path $PSScriptRoot 'exodus-runtime.patch'
$brandIcon = Join-Path $root 'app/Resources/Brand/grimoire-exodus.ico'
$brandHash = (Get-FileHash -LiteralPath $brandIcon -Algorithm SHA256).Hash
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'app/Runtime/RuffleNative' }
$recipeHash = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
$noticeHash = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'NOTICE.md') -Algorithm SHA256).Hash
$patchHash = (Get-FileHash -LiteralPath $patch -Algorithm SHA256).Hash
$catalogPath = Join-Path $OutputDirectory 'runtime.json'
$dll = Join-Path $OutputDirectory 'exodus_ruffle.dll'
if ((Test-Path -LiteralPath $catalogPath) -and (Test-Path -LiteralPath $dll)) {
    $catalog = Get-Content -LiteralPath $catalogPath -Raw | ConvertFrom-Json
    if ($catalog.abi -eq 2 -and $catalog.brandIconSha256 -ceq $brandHash -and [bool]$catalog.testHooks -eq $IncludeTestHooks.IsPresent -and $catalog.sourceCommit -ceq $commit -and $catalog.patchSha256 -ceq $patchHash -and
        $catalog.crt -ceq 'static' -and $catalog.recipeSha256 -ceq $recipeHash -and $catalog.noticeSha256 -ceq $noticeHash -and $catalog.sha256 -ceq (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash) { return }
}
if (!(Get-Command cargo -ErrorAction SilentlyContinue) -or !(Get-Command git -ErrorAction SilentlyContinue)) {
    throw 'Building native Ruffle requires Rust 1.96.0, Git, and the Visual C++ Windows toolchain.'
}
if (!(Test-Path -LiteralPath $source)) {
    & git clone --filter=blob:none --no-checkout https://github.com/zsxbb/grimcodex-ruffle.git $source
    if ($LASTEXITCODE) { throw 'Cloning the pinned native runtime failed.' }
    & git -C $source sparse-checkout init --cone
    & git -C $source sparse-checkout set engine/ruffle engine/LICENSE data
    & git -C $source checkout $commit
    if ($LASTEXITCODE) { throw 'Checking out the pinned native runtime failed.' }
}
if ((& git -C $source rev-parse HEAD).Trim() -cne $commit) { throw 'The native runtime source revision differs from its pin.' }
$winitArchive = Join-Path $root '.tools/cache/winit-0.30.13.crate'
$winitHash = 'A6755FA58A9F8350BD1E472D4C3FCC25F824EC358933BBA33306D0B63DF5978D'
if (!(Test-Path -LiteralPath $winitArchive)) {
    Invoke-WebRequest -Uri 'https://static.crates.io/crates/winit/winit-0.30.13.crate' -OutFile $winitArchive
}
if ((Get-FileHash -LiteralPath $winitArchive -Algorithm SHA256).Hash -cne $winitHash) { throw 'The pinned windowing dependency failed verification.' }
$winit = Join-Path $source 'engine/ruffle/patches/exodus-winit'
New-Item -ItemType Directory -Force -Path $winit | Out-Null
& tar.exe -xf $winitArchive -C $winit --strip-components=1
if ($LASTEXITCODE) { throw 'Extracting the pinned windowing dependency failed.' }
$eventLoop = Join-Path $winit 'src/event_loop.rs'
$eventSource = Get-Content -LiteralPath $eventLoop -Raw
if (!$eventSource.Contains('if EVENT_LOOP_CREATED.swap(true, Ordering::Relaxed) {')) { throw 'The windowing API changed.' }
$eventSource.Replace('if EVENT_LOOP_CREATED.swap(true, Ordering::Relaxed) {',
    'if !cfg!(windows) && EVENT_LOOP_CREATED.swap(true, Ordering::Relaxed) {') | Set-Content -LiteralPath $eventLoop -Encoding UTF8 -NoNewline
& git -C $source apply --reverse --check $patch 2>$null
if ($LASTEXITCODE) {
    & git -C $source apply --check $patch
    if ($LASTEXITCODE) { throw 'The native source differs from the pinned revision and adapter patch.' }
    & git -C $source apply $patch
    if ($LASTEXITCODE) { throw 'Applying the native ABI adapter failed.' }
}
# The repository-owned icon is also used by the native child windows. Generate
# its RGBA form locally; generated assets and native binaries stay untracked.
$assets = Join-Path $source 'engine/ruffle/desktop/assets'
Copy-Item -LiteralPath $brandIcon -Destination (Join-Path $assets 'exodus.ico') -Force
Add-Type -AssemblyName System.Drawing
$icon = New-Object Drawing.Icon($brandIcon, 64, 64)
$bitmap = $icon.ToBitmap()
try {
    $rgba = New-Object byte[] (64 * 64 * 4)
    for ($y = 0; $y -lt 64; $y++) {
        for ($x = 0; $x -lt 64; $x++) {
            $color = $bitmap.GetPixel($x, $y)
            $offset = ($y * 64 + $x) * 4
            $rgba[$offset] = $color.R; $rgba[$offset+1] = $color.G
            $rgba[$offset+2] = $color.B; $rgba[$offset+3] = $color.A
        }
    }
    [IO.File]::WriteAllBytes((Join-Path $assets 'exodus-icon-64.rgba'), $rgba)
}
finally { $bitmap.Dispose(); $icon.Dispose() }
Push-Location $root
$previousFlags = $env:RUSTFLAGS
$previousTarget = $env:CARGO_TARGET_DIR
$previousJobs = $env:CARGO_BUILD_JOBS
$previousEncodedFlags = $env:CARGO_ENCODED_RUSTFLAGS
try {
    $env:RUSTFLAGS = $null
    $env:CARGO_ENCODED_RUSTFLAGS = @('--cfg=web_sys_unstable_apis', '-Ctarget-feature=+crt-static',
        '-Clink-arg=/PDBALTPATH:%_PDB%', "--remap-path-prefix=$env:USERPROFILE=build-user", "--remap-path-prefix=$root=workspace") -join [char]31
    $env:CARGO_TARGET_DIR = Join-Path $source 'engine/ruffle/target-static'
    $env:CARGO_BUILD_JOBS = '2'
    $features = if ($IncludeTestHooks) { 'software_video,lzma,exodus-test-hooks' } else { 'software_video,lzma' }
    & cargo +1.96.0 build --manifest-path (Join-Path $source 'engine/ruffle/Cargo.toml') -p ruffle_desktop --lib --release --locked --no-default-features --features $features
    if ($LASTEXITCODE) { throw 'Compiling the native Ruffle DLL failed.' }
}
finally { $env:RUSTFLAGS=$previousFlags; $env:CARGO_TARGET_DIR=$previousTarget; $env:CARGO_BUILD_JOBS=$previousJobs; $env:CARGO_ENCODED_RUSTFLAGS=$previousEncodedFlags; Pop-Location }
$builtDll = Join-Path $source 'engine/ruffle/target-static/release/exodus_ruffle.dll'
if (!(Test-Path -LiteralPath $builtDll)) { throw 'The native compiler did not produce the required DLL.' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
Copy-Item -LiteralPath $builtDll -Destination $dll -Force
Copy-Item -LiteralPath (Join-Path $source 'engine/LICENSE') -Destination (Join-Path $OutputDirectory 'LICENSE-GPL-3.0.txt') -Force
Copy-Item -LiteralPath (Join-Path $source 'engine/ruffle/LICENSE.md') -Destination (Join-Path $OutputDirectory 'LICENSE-Ruffle.md') -Force
Copy-Item -LiteralPath (Join-Path $winit 'LICENSE') -Destination (Join-Path $OutputDirectory 'LICENSE-winit.txt') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'NOTICE.md') -Destination $OutputDirectory -Force
Copy-Item -LiteralPath $patch -Destination $OutputDirectory -Force
Copy-Item -LiteralPath $PSCommandPath -Destination (Join-Path $OutputDirectory 'Build-NativeRuntime.ps1') -Force
[ordered]@{ abi=2; architecture='x64'; crt='static'; testHooks=$IncludeTestHooks.IsPresent; brandIconSha256=$brandHash; recipeSha256=$recipeHash; noticeSha256=$noticeHash; sourceCommit=$commit; patchSha256=$patchHash;
    sha256=(Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash;
    sourceUrl="https://github.com/zsxbb/grimcodex-ruffle/tree/$commit/engine" } |
    ConvertTo-Json | Set-Content -LiteralPath $catalogPath -Encoding UTF8
Write-Output 'PASS: compiled and staged the pinned x64 native Ruffle ABI and source notices.'
