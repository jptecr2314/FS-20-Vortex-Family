# Standalone synthetic test. The workspace is an empty, dedicated output folder.
param([Parameter(Mandatory)][string]$Workspace,[Parameter(Mandatory)][string]$core,[Parameter(Mandatory)][string]$csc)
$ErrorActionPreference='Stop'
$Family=(Resolve-Path "$PSScriptRoot/../..").Path
if(!(Test-Path $Workspace)){New-Item $Workspace -ItemType Directory|Out-Null}
$src="$Family/src"
$text=Get-Content "$PSScriptRoot/TestInterop.cs.in" -Raw
$menu=Get-Content "$src/Fs20FamilyMenu.cs" -Raw
$map=Get-Content "$src/WSO/Fs20NavigationMap.cs" -Raw
$i=$menu.IndexOf('private static System.IDisposable initHook')
$j=$menu.LastIndexOf('    }',$menu.IndexOf('public sealed class Fs20OverlayCancel'))
$text=$text.Replace('// MENU',$menu.Substring($i,$j-$i))
$i=$map.IndexOf('private delegate void NextMap')
$j=$map.IndexOf('private static bool HandleMap',$i)
$text=$text.Replace('// MAP',$map.Substring($i,$j-$i))
Set-Content "$Workspace/Interop.cs" $text -Encoding utf8NoBOM
& $csc /nologo /target:exe /optimize+ /langversion:latest "/reference:$core/0Harmony.dll" "/out:$Workspace/Interop.exe" "$Workspace/Interop.cs" "$src/Fs20Modules.cs" "$src/Fs20VariantPolicy.cs" "$src/Fs20StoreInterop.cs"
if($LASTEXITCODE){throw 'interop build'}
$failed=@()
foreach($case in 'clean','valid','stale','removed','late','peer-late'){
 & "$Workspace/Interop.exe" $core $case
 if($LASTEXITCODE){$failed+=$case}
}
if($failed){throw "Interop failure $failed"}


