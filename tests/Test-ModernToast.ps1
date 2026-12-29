[CmdletBinding()]
param([ValidateSet('Debug','Release')][string]$Configuration='Debug',[string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$output=if($OutputDirectory){[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $root $OutputDirectory}))}else{Join-Path $root "app/bin/$Configuration"}
$client=Join-Path $output 'Grimoire Exodus.exe'
$alias=Join-Path $output 'Grimoire.dll'
$probe=Join-Path $output "ModernToastSmoke-$PID.exe"
if(Test-Path -LiteralPath $alias){throw 'The smoke test will not overwrite an existing assembly probe.'}
Copy-Item -LiteralPath $client -Destination $alias
try {
 $compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
 & $compiler /nologo /target:exe /platform:x86 /langversion:5 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/reference:$client" "/reference:$output/Newtonsoft.Json.dll" "/reference:$output/Microsoft.Web.WebView2.Core.dll" "/reference:$output/Microsoft.Web.WebView2.WinForms.dll" "/out:$probe" (Join-Path $PSScriptRoot ModernToastSmoke.cs)
 if($LASTEXITCODE -ne 0){throw 'Native notification smoke test compilation failed.'}
 Copy-Item -LiteralPath "$client.config" -Destination "$probe.config"
 & $probe (Join-Path $output native-toast-preview.png)
 if($LASTEXITCODE -ne 0){throw 'Native notification smoke test failed.'}
}finally{
 foreach($file in @($alias,$probe,"$probe.config")){if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}}
}
