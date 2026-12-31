# Standalone synthetic test. The workspace is an empty, dedicated output folder.
param([Parameter(Mandatory)][string]$Workspace,[Parameter(Mandatory)][string]$core,[Parameter(Mandatory)][string]$csc)
$ErrorActionPreference='Stop'
$Family=(Resolve-Path "$PSScriptRoot/../..").Path
if(!(Test-Path $Workspace)){New-Item $Workspace -ItemType Directory|Out-Null}
$src="$Family/src"
$t=Get-Content "$PSScriptRoot/Roster.cs.in" -Raw
$m=Get-Content "$src/Fs20FamilyMenu.cs" -Raw
$i=$m.IndexOf('private sealed class LateRoster')
$j=$m.IndexOf('// Shared Airframes reads',$i)
$t.Replace('// ROSTER',$m.Substring($i,$j-$i))|Set-Content "$Workspace/Roster.cs" -Encoding utf8NoBOM
& $csc /nologo /target:exe /optimize+ /langversion:latest "/reference:$core/0Harmony.dll" "/out:$Workspace/Roster.exe" "$Workspace/Roster.cs" "$src/Fs20VariantPolicy.cs"
if($LASTEXITCODE){throw 'roster build'}
& "$Workspace/Roster.exe" $core
if($LASTEXITCODE){throw "roster recovery"}


