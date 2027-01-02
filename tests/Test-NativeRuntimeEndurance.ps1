[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [string]$OutputDirectory,
    [ValidateRange(10,86400)][int]$Seconds=28800,
    [ValidateRange(1,6)][int]$Clients=6,
    [switch]$PreviewThemes
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if(!$OutputDirectory){$OutputDirectory=Join-Path $root "app/bin/$Configuration/x64"}
$relative='app/obj/native-endurance/'+[Guid]::NewGuid().ToString('N')
$testRoot=Join-Path $root $relative
$payload=Join-Path $testRoot 'payload'
New-Item -ItemType Directory -Path $payload -Force|Out-Null
Get-ChildItem -LiteralPath $OutputDirectory -Force|Copy-Item -Destination $payload -Recurse
$catalog=Get-Content -LiteralPath (Join-Path $payload 'RuffleNative/runtime.json') -Raw|ConvertFrom-Json
if($catalog.testHooks){throw 'Endurance qualification requires the production native runtime.'}
& (Join-Path $root 'game-client/Build-DesktopSwf.ps1') -EntryPoint tests/fixtures/NativeRuntimeFixture.as -OutputPath ($relative+'/performance.swf')
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$compiler=& $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\Roslyn\csc.exe'|Select-Object -First 1
if(!$compiler){throw 'The Windows C# toolchain is required.'}
$references=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xml.Linq.dll','System.Web.dll')
$references+=@('Grimoire Exodus.exe','Newtonsoft.Json.dll','AxInterop.ShockwaveFlashObjects.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')|ForEach-Object{Join-Path $payload $_}
Copy-Item -LiteralPath (Join-Path $payload 'Grimoire Exodus.exe') -Destination (Join-Path $payload 'Grimoire.dll')
$probe=Join-Path $payload 'NativeEndurance.exe'
$arguments=$references|ForEach-Object{'/reference:'+$_}
& $compiler /nologo /target:exe /langversion:7.3 /platform:x64 $arguments "/win32manifest:$(Join-Path $root 'app/obj/native-manifests/Grimoire.x64.manifest')" "/out:$probe" (Join-Path $PSScriptRoot 'NativeRuntimeEnduranceSmoke.cs')
if($LASTEXITCODE){throw 'Compiling the endurance probe failed.'}
Write-Output ('Endurance artifacts: '+$relative)
$mode=if($PreviewThemes){'Themes'}else{'Endurance'}
& $probe (Join-Path $testRoot 'performance.swf') (Join-Path $testRoot 'result.json') $Seconds $Clients $mode
if($LASTEXITCODE){throw 'The native endurance run failed; inspect its scoped result.'}
