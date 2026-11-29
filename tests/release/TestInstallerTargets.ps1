param([Parameter(Mandatory)][string]$Output,[string]$Source=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Output){throw 'Preserve earlier installer evidence.'}
# Existing test covers manual layout, file locks, rollback, legacy migration,
# custom paint/config preservation and reinstallation, using synthetic files.
& (Join-Path $Source 'tools/TestFs20DemandInstaller.ps1') -Output (Join-Path $Output 'manual') -Source $Source
$package=Join-Path $Output 'manual/package'
$game=Join-Path $Output 'nomm-game'
$plugins=Join-Path $game 'BepInEx/plugins'
$family=Join-Path $plugins 'fs20vortexfamily/BepInEx/plugins/VortexConventional'
New-Item -ItemType Directory -Path "$family/Paints","$plugins/Other","$game/BepInEx/config" -Force|Out-Null
[IO.File]::WriteAllText("$family/VortexConventional.dll",'old-nomm-family')
[IO.File]::WriteAllText("$plugins/fs20vortexfamily/meta.json",'{"id":"fs20vortexfamily","managedBy":"fixture"}')
[IO.File]::WriteAllText("$family/Paints/custom.fs20paint",'custom-paint')
[IO.File]::WriteAllText("$plugins/Other/keep.dll",'unrelated-mod')
[IO.File]::WriteAllText("$game/BepInEx/config/fs20.cfg",'user-settings')
$keep=@("$plugins/fs20vortexfamily/meta.json","$family/Paints/custom.fs20paint","$plugins/Other/keep.dll","$game/BepInEx/config/fs20.cfg")
$before=@{};foreach($path in $keep){$before[$path]=(Get-FileHash -LiteralPath $path).Hash}
$old=(Get-FileHash -LiteralPath "$family/VortexConventional.dll").Hash
$receipt=& "$Source/Install.ps1" -GamePath $game -PackageRoot $package
if([IO.Path]::GetFullPath($receipt.InstalledDll)-ne[IO.Path]::GetFullPath("$family/VortexConventional.dll")){throw 'NOMM installation created the wrong target.'}
if(Test-Path -LiteralPath (Join-Path $plugins 'VortexConventional')){throw 'NOMM install created a duplicate manual folder.'}
if(@(Get-ChildItem -LiteralPath $plugins -File -Recurse -Filter VortexConventional.dll).Count-ne1){throw 'NOMM target not unique.'}
foreach($path in $keep){if((Get-FileHash -LiteralPath $path).Hash-ne$before[$path]){throw 'NOMM metadata/custom/config/unrelated file changed.'}}
if((Get-FileHash -LiteralPath (Join-Path $receipt.Backup 'previous/VortexConventional.dll')).Hash-ne$old){throw 'NOMM rollback copy differs.'}
New-Item -ItemType Directory -Path "$plugins/duplicate"|Out-Null
[IO.File]::WriteAllText("$plugins/duplicate/VortexConventional.dll",'ambiguous-copy')
function Inventory {
 $items=@{};Get-ChildItem -LiteralPath $game -File -Recurse|ForEach-Object {$items[$_.FullName]=(Get-FileHash -LiteralPath $_.FullName).Hash};return $items
}
$snapshot=Inventory;$rejected=$false
try{& "$Source/Install.ps1" -GamePath $game -PackageRoot $package|Out-Null}catch{
 if($_.Exception.Message-notmatch'Multiple family DLLs'){throw};$rejected=$true
}
$after=Inventory
if(!$rejected-or$snapshot.Count-ne$after.Count){throw 'Ambiguous installation was not refused without writes.'}
foreach($key in $snapshot.Keys){if($snapshot[$key]-ne$after[$key]){throw 'Refused ambiguous install modified files.'}}
@{passed=$true;scope='Synthetic manual and nested NOMM installations only; no user game touched';manualChecks=4;nommTargetReused=$true;nommMetadataPreserved=$true;rollbackVerified=$true;duplicateRefusedWithoutWrites=$true}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $Output 'targets.json') -Encoding utf8NoBOM
Write-Output 'Installer target checks passed: manual, NOMM and ambiguous-copy refusal.'
