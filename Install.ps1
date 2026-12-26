param([Parameter(Mandatory=$true)][string]$GamePath,[string]$PackageRoot=$PSScriptRoot,[switch]$CheckOnly)
$ErrorActionPreference='Stop'
$game=[IO.Path]::GetFullPath($GamePath);$plugins=Join-Path $game 'BepInEx/plugins'
if(!(Test-Path -LiteralPath $plugins)){throw 'BepInEx/plugins was not found in GamePath.'}
if($CheckOnly){
 # Read assembly names without loading or executing any installed plugin.
 $core=Join-Path $game 'BepInEx/core/BepInEx.dll'
 if(!(Test-Path -LiteralPath $core)){throw 'BepInEx core is missing. Install BepInEx 5.4.23.6.'}
 $loader=[Reflection.AssemblyName]::GetAssemblyName($core).Version
 if($loader.Major -ne 5 -or $loader -lt [version]'5.4.23.6'){throw "Found BepInEx $loader. Use 5.4.23.6."}
 $blueprints=@()
 $families=@()
 foreach($file in Get-ChildItem -LiteralPath $plugins -File -Filter '*.dll' -Recurse){
  try{$id=[Reflection.AssemblyName]::GetAssemblyName($file.FullName)}
  catch [BadImageFormatException]{continue}
  if($id.Name -eq 'com.nikkorap.blueprinter'){$blueprints+=$id.Version}
  if($id.Name -eq 'VortexConventional'){$families+=$file}
  if($id.Name -eq 'Fs20SharedAirframes'){throw 'Obsolete standalone Shared Airframes detected. Use the integrated family package.'}
 }
 if($blueprints.Count -ne 1 -or $blueprints[0] -lt [version]'2.2.0.0'){throw "Expected one Blueprinter 2.2.0 or later. Found $($blueprints.Count) matching DLLs ($blueprints)."}
 if($families.Count -ne 1){throw "Expected one VortexConventional DLL under BepInEx/plugins. Found $($families.Count). Extract the runtime ZIP once, with BuiltinPaints beside the DLL."}
 $source=$families[0].DirectoryName
}else{
$source=Join-Path $PackageRoot 'BepInEx/plugins/VortexConventional'
if(!(Test-Path -LiteralPath (Join-Path $source 'VortexConventional.dll'))){$source=Join-Path $PackageRoot 'build/BepInEx/plugins/VortexConventional'}
if(!(Test-Path -LiteralPath (Join-Path $source 'VortexConventional.dll'))){throw 'Build or extract the complete package first.'}
foreach($process in Get-Process -Name NuclearOption -ErrorAction SilentlyContinue){
 if($process.Path-and[IO.Path]::GetDirectoryName($process.Path)-eq$game){throw 'Close Nuclear Option before installing. The installer will not close it.'}
}
}
if(!(Test-Path -LiteralPath (Join-Path $source 'BuiltinPaints/catalog.json'))){throw 'Missing BuiltinPaints/catalog.json beside VortexConventional.dll. Extract the full runtime ZIP.'}
$catalog=Get-Content -LiteralPath (Join-Path $source 'BuiltinPaints/catalog.json') -Raw|ConvertFrom-Json
if($catalog.schemaVersion-ne2-or$catalog.paints.Count-ne12){throw 'Incomplete built-in paint catalog.'}
$bundles=@(@{file=$catalog.basisFile;hash=$catalog.basisSha256})+@($catalog.paints|ForEach-Object {@{file=$_.bundleFile;hash=$_.bundleSha256}})
foreach($bundle in $bundles){
 if([string]::IsNullOrWhiteSpace($bundle.file)-or[IO.Path]::GetFileName($bundle.file)-ne$bundle.file-or$bundle.file.Contains('..')){throw 'Invalid paint bundle path.'}
 $path=Join-Path $source ('BuiltinPaints/'+$bundle.file)
 if(!(Test-Path -LiteralPath $path)-or(Get-FileHash -LiteralPath $path).Hash-ne$bundle.hash){throw ('Missing or corrupt paint bundle: '+$bundle.file)}
}
# All five Pathfinder files ship together under the family's MIT license.
$pathfinderFiles=@(
 'Pathfinder/StagedReconPrototype.dll'
 'Pathfinder/SR-116 Pathfinder Content_0.5.0.nobp'
 'Pathfinder/README.md'
 'Pathfinder/AI_ASSISTANCE.md'
 'Pathfinder/THIRD_PARTY_NOTICES.md'
)
$packageSource=Join-Path $PackageRoot 'BepInEx/plugins/VortexConventional'
if(!(Test-Path -LiteralPath (Join-Path $packageSource 'VortexConventional.dll') -PathType Leaf)){
 $packageSource=Join-Path $PackageRoot 'build/BepInEx/plugins/VortexConventional'
}
$verifyPackage=$CheckOnly -and (Test-Path -LiteralPath (Join-Path $packageSource 'VortexConventional.dll') -PathType Leaf)
foreach($familyRoot in @($source,$packageSource|Select-Object -Unique)){
 if($familyRoot -ne $source -and !$verifyPackage){continue}
 $podRoot=Join-Path $familyRoot 'Pathfinder'
 if(!(Test-Path -LiteralPath $podRoot -PathType Container) -or ((Get-Item -LiteralPath $podRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Expected a regular Pathfinder folder beside VortexConventional.dll.'}
}
foreach($name in (@('LICENSE')+$pathfinderFiles)){
 $filePath=Join-Path $source $name
 if(!(Test-Path -LiteralPath $filePath -PathType Leaf)){throw ('Missing family file: '+$name)}
 $item=Get-Item -LiteralPath $filePath -Force
 if(!$item.Length -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw ('Invalid family file: '+$name)}
 if($verifyPackage){
  $reference=Join-Path $packageSource $name
  if(!(Test-Path -LiteralPath $reference -PathType Leaf) -or (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $reference -Algorithm SHA256).Hash){throw ('Installed file differs from the selected package: '+$name)}
 }
}
if($CheckOnly){
 $dll=$families[0].FullName
 $shipped=Join-Path $PackageRoot 'BepInEx/plugins/VortexConventional/VortexConventional.dll'
 $digest=(Get-FileHash -LiteralPath $dll).Hash
 if((Test-Path -LiteralPath $shipped) -and $digest -ne (Get-FileHash -LiteralPath $shipped).Hash){throw 'The installed family DLL differs from the selected ZIP.'}
 [pscustomobject]@{BepInEx=$loader.ToString();Blueprinter=$blueprints[0].ToString();InstalledDll=$dll;SHA256=$digest;VerifiedBundles=$bundles.Count;PathfinderFiles=$pathfinderFiles.Count;ComparedWithPackage=$verifyPackage;Scope='Files only. In a mission select FS-20, then a variant. Check the host settings and available hangars.'}
 return
}
$relative=@(Get-ChildItem -LiteralPath $source -File|ForEach-Object Name)+@('BuiltinPaints/catalog.json')+@($bundles|ForEach-Object {'BuiltinPaints/'+$_.file})
$relative+=$pathfinderFiles
$relative=@($relative|Select-Object -Unique)
$existing=@(Get-ChildItem -LiteralPath $plugins -Filter VortexConventional.dll -File -Recurse)
if($existing.Count-gt1){throw 'Multiple family DLLs found. Resolve duplicates before installing; no files changed.'}
$target=if($existing.Count-eq1){Split-Path $existing[0].FullName}else{Join-Path $plugins 'VortexConventional'}
if([IO.Path]::GetFullPath($source)-eq[IO.Path]::GetFullPath($target)){throw 'Package source must be outside the installed plugin directory.'}
$podTarget=Join-Path $target 'Pathfinder'
if((Test-Path -LiteralPath $podTarget) -and (!(Test-Path -LiteralPath $podTarget -PathType Container) -or ((Get-Item -LiteralPath $podTarget -Force).Attributes -band [IO.FileAttributes]::ReparsePoint))){throw 'Expected a regular destination folder for Pathfinder.'}
foreach($name in $pathfinderFiles){
 $dest=Join-Path $target $name
 if((Test-Path -LiteralPath $dest) -and (!(Test-Path -LiteralPath $dest -PathType Leaf) -or ((Get-Item -LiteralPath $dest -Force).Attributes -band [IO.FileAttributes]::ReparsePoint))){throw ('Invalid Pathfinder destination: '+$name)}
}
$legacy=@(Get-ChildItem -LiteralPath $plugins -Filter Fs20SharedAirframes.dll -File -Recurse)
foreach($path in (@($relative|ForEach-Object {Join-Path $target $_})+@($legacy|ForEach-Object FullName))){
 if(Test-Path -LiteralPath $path){$handle=[IO.File]::Open($path,'Open','ReadWrite','None');$handle.Dispose()}
}
$backup=Join-Path $game ('BepInEx/fs20-backups/'+[Guid]::NewGuid().ToString('N'))
$stage=Join-Path $backup 'incoming';$previous=Join-Path $backup 'previous'
New-Item -ItemType Directory -Path $stage,$previous -Force|Out-Null
$files=@();$moved=@();$written=@()
foreach($name in $relative){
 $incoming=Join-Path $source $name;$staged=Join-Path $stage $name;$installed=Join-Path $target $name;$saved=Join-Path $previous $name
 New-Item -ItemType Directory -Path (Split-Path $staged) -Force|Out-Null;Copy-Item -LiteralPath $incoming -Destination $staged
 $existed=Test-Path -LiteralPath $installed
 if($existed){New-Item -ItemType Directory -Path (Split-Path $saved) -Force|Out-Null;Copy-Item -LiteralPath $installed -Destination $saved}
 $files+=@{relative=$name;installed=$installed;saved=$saved;staged=$staged;existed=$existed;sha256=(Get-FileHash -LiteralPath $staged).Hash}
}
try{
 foreach($file in $legacy){
  $full=[IO.Path]::GetFullPath($file.FullName)
  if(!$full.StartsWith([IO.Path]::GetFullPath($plugins)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Legacy DLL escaped the plugin directory.'}
  $saved=Join-Path $backup ('legacy-'+$moved.Count+'.dll');Move-Item -LiteralPath $full -Destination $saved;$moved+=@{Original=$full;Backup=$saved}
 }
 foreach($file in $files){
  New-Item -ItemType Directory -Path (Split-Path $file.installed) -Force|Out-Null
  $written+=,$file;Copy-Item -LiteralPath $file.staged -Destination $file.installed -Force
  if((Get-FileHash -LiteralPath $file.installed).Hash-ne$file.sha256){throw ('Installed hash differs: '+$file.relative)}
 }
}catch{
 foreach($file in $written){if($file.existed){Copy-Item -LiteralPath $file.saved -Destination $file.installed -Force}elseif(Test-Path -LiteralPath $file.installed){Remove-Item -LiteralPath $file.installed}}
 foreach($file in $moved){Move-Item -LiteralPath $file.Backup -Destination $file.Original -Force};throw
}
$receipt=[pscustomobject]@{Plugin='FS-20 Vortex Family';InstalledDll=(Join-Path $target 'VortexConventional.dll');RemovedLegacyDlls=$moved.Count;Backup=$backup;Files=@($files|ForEach-Object {@{path=$_.relative;sha256=$_.sha256}})}
$receipt|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $backup 'installation.json') -Encoding UTF8
$receipt
