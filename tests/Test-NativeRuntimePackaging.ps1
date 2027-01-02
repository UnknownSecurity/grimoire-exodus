[CmdletBinding()]
param([string]$StageDirectory, [string]$PortableZip)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if(!$StageDirectory){$StageDirectory=Join-Path $root 'installer/obj/stage'}
if(!$PortableZip){$PortableZip=(Get-ChildItem -LiteralPath (Join-Path $root 'dist') -Filter 'Grimoire-Exodus-Portable-*.zip'|Sort-Object LastWriteTime -Descending|Select-Object -First 1).FullName}
function Read-Machine([string]$Path){
    $reader=New-Object IO.BinaryReader([IO.File]::OpenRead($Path))
    try{$reader.BaseStream.Position=0x3c;$offset=$reader.ReadInt32();$reader.BaseStream.Position=$offset;if($reader.ReadUInt32() -ne 0x4550){throw 'Invalid PE image.'};return $reader.ReadUInt16()}
    finally{$reader.Dispose()}
}
if((Read-Machine (Join-Path $StageDirectory 'Grimoire Exodus.exe')) -ne 0x14c){throw 'The root entry point must support x86 Windows.'}
foreach($file in @('x64/Grimoire Exodus.exe','x64/Flash.ocx','x64/RuffleNative/exodus_ruffle.dll')){
    if((Read-Machine (Join-Path $StageDirectory $file)) -ne 0x8664){throw 'An x64 runtime component has the wrong PE architecture.'}
}
if((Read-Machine (Join-Path $StageDirectory 'Flash.ocx')) -ne 0x14c){throw 'The original x86 Flash runtime was not preserved.'}
if(Get-ChildItem -LiteralPath $StageDirectory -Recurse -File -Filter '*.pdb'|Select-Object -First 1){throw 'Compiler symbols must not enter the application payload.'}
[xml]$harvest=Get-Content -LiteralPath (Join-Path $root 'installer/obj/ApplicationFiles.wxs') -Raw
$ns=New-Object Xml.XmlNamespaceManager($harvest.NameTable);$ns.AddNamespace('w','http://schemas.microsoft.com/wix/2006/wi')
$components=$harvest.SelectNodes('//w:Component[w:File[contains(@Source,"\x64\")]]',$ns)
if(!$components.Count){throw 'The unified installer contains no x64 runtime subtree.'}
foreach($component in $components){if($component.SelectSingleNode('w:Condition',$ns).InnerText -cne 'VersionNT64'){throw 'An x64 component can be installed on 32-bit Windows.'}}
$catalog=Get-Content -LiteralPath (Join-Path $StageDirectory 'x64/RuffleNative/runtime.json') -Raw|ConvertFrom-Json
if($catalog.abi -ne 2 -or $catalog.testHooks -or $catalog.architecture -cne 'x64' -or $catalog.crt -cne 'static'){throw 'The staged native ABI metadata is invalid.'}
if((Get-FileHash -LiteralPath (Join-Path $StageDirectory 'x64/RuffleNative/exodus_ruffle.dll')).Hash -cne $catalog.sha256){throw 'The staged native DLL does not match its verified catalog.'}
$nativeText=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $StageDirectory 'x64/RuffleNative/exodus_ruffle.dll')))
foreach($marker in @('__exodus_test_block','__exodus_test_gpu_resources','__exodus_test_device_loss','__exodus_test_ui_theme','__exodus_test_memory')){
    if($nativeText.Contains($marker)){throw 'Test-only native entry points must not enter the application payload.'}
}
$nativeText=$null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead($PortableZip)
try{
    foreach($name in @('Grimoire Exodus.exe','Grimoire.Updater.exe','Flash.ocx','Bot/','x64/Grimoire Exodus.exe','x64/Flash.ocx','x64/RuffleNative/exodus_ruffle.dll','x64/RuffleNative/NOTICE.md','x64/RuffleNative/exodus-runtime.patch','x64/RuffleNative/LICENSE-GPL-3.0.txt','x64/OfficialPlugins/Grimoire.Official.Mcp.dll')){
        if(!@($zip.Entries|Where-Object{$_.FullName.Replace('\','/').StartsWith($name,[StringComparison]::Ordinal)}).Count){throw 'The unified portable package is missing a required component.'}
    }
    foreach($name in @('exodus_ruffle.dll','runtime.json','exodus-runtime.patch','NOTICE.md')){
        $entry=@($zip.Entries|Where-Object{$_.FullName.Replace('\','/') -ceq ('x64/RuffleNative/'+$name)})
        if($entry.Count -ne 1){throw 'A portable native component is missing or ambiguous.'}
        $stream=$entry[0].Open();$hash=[Security.Cryptography.SHA256]::Create()
        try{$portableHash=[BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','')}
        finally{$stream.Dispose();$hash.Dispose()}
        if($portableHash -cne (Get-FileHash -LiteralPath (Join-Path $StageDirectory ('x64/RuffleNative/'+$name))).Hash){throw 'The portable native payload differs from the MSI staging payload.'}
    }
}finally{$zip.Dispose()}
Write-Output 'PASS: unified payload architectures, native digest/ABI/licenses, x64 MSI conditions, and portable/official-plugin parity.'
