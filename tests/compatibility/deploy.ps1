# Standalone synthetic test. The workspace is an empty, dedicated output folder.
param([Parameter(Mandatory)][string]$Workspace,[Parameter(Mandatory)][string]$core,[Parameter(Mandatory)][string]$csc)
$ErrorActionPreference='Stop'
$Family=(Resolve-Path "$PSScriptRoot/../..").Path
if(!(Test-Path $Workspace)){New-Item $Workspace -ItemType Directory|Out-Null}
$src="$Family/src"
function Select-Excerpt([string]$file,[string]$start,[string]$end){
 $source=(Get-Content "$src/$file.cs" -Raw).Replace([string][char]13,'')
 $from=$source.IndexOf($start)
 $to=$source.IndexOf($end,$from)
 if($from -lt 0 -or $to -le $from){throw "missing $start"}
 return $source.Substring($from,$to-$from)
}
$t=Get-Content "$PSScriptRoot/Deployment.cs.in" -Raw
$t=$t.Replace('// STOCK',(Select-Excerpt SharedAirframes/SharedAirframesPlugin 'internal static class SupplyReads' '[HarmonyPatch(typeof(FactionHQ), "ModifyUnitSupply")]').Insert(0,"[HarmonyPatch] "))
$t=$t.Replace('// GATE',(Select-Excerpt Multiplayer/Fs20NetworkSession 'private static bool AllowStart()' 'private static bool PrepareTransport('))
$t=$t.Replace('// POLICY',(Select-Excerpt Fs20VariantAvailability 'internal static ushort EffectiveMask' 'internal static void Configure('))
$t=$t.Replace('// CHOICES',(Select-Excerpt Fs20VariantAvailability 'internal static List<AircraftDefinition> ForAI' ([char]10+'    }')))
Set-Content "$Workspace/Deployment.cs" $t -Encoding utf8NoBOM
& $csc /nologo /target:exe /optimize+ /langversion:latest "/reference:$core/0Harmony.dll" "/out:$Workspace/Deployment.exe" "$Workspace/Deployment.cs" "$src/Fs20Modules.cs" "$src/Fs20VariantPolicy.cs"
if($LASTEXITCODE){throw 'deployment build'}
foreach($case in 'clean','missing','double','stock'){
 & "$Workspace/Deployment.exe" $core $case
 if($LASTEXITCODE){throw "deployment failure $case"}
}

