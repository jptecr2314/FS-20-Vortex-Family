param(
 [string]$GamePath=$env:NUCLEAR_OPTION_PATH,
 [string]$VortexAssembly,
 [string]$Compiler
)
$ErrorActionPreference='Stop'

if(!$GamePath){$GamePath='C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option'}
if(!$Compiler){
 & (Join-Path $PSScriptRoot 'restore-compiler.ps1')
 $Compiler=Join-Path $PSScriptRoot '.deps/compiler/tasks/net472/csc.exe'
}
$spec=Get-Content (Join-Path $PSScriptRoot 'build-spec.json') -Raw|ConvertFrom-Json
$managed=Join-Path $GamePath 'NuclearOption_Data/Managed'
$core=Join-Path $GamePath 'BepInEx/core'
$out=Join-Path $PSScriptRoot ('build/BepInEx/plugins/'+$spec.folder)
New-Item -ItemType Directory -Path $out -Force|Out-Null
$baker=Join-Path $PSScriptRoot 'build/BakeBuddyFinish.exe'
& $Compiler /nologo /target:exe /langversion:latest /optimize+ /deterministic+ "/out:$baker" "$PSScriptRoot/tools/BakeBuddyFinish.cs"
if($LASTEXITCODE){throw 'Buddy baker compilation failed'}
& $baker "$PSScriptRoot/build/BuddyFinish.bin"
if($LASTEXITCODE){throw 'Buddy finish bake failed'}
$references=$spec.managed|ForEach-Object {Join-Path $managed $_}
$references+=@('BepInEx.dll','0Harmony.dll')|ForEach-Object {Join-Path $core $_}
if($spec.parent){
 if(!$VortexAssembly){$VortexAssembly=Join-Path $GamePath 'BepInEx/plugins/VortexConventional/VortexConventional.dll'}
 $references+=$VortexAssembly
}
foreach($file in $references){if(!(Test-Path -LiteralPath $file)){throw "Required local dependency not found: $file"}}
$argsList=@('/nologo','/target:library','/langversion:latest','/nostdlib+','/deterministic+',('/pathmap:'+$PSScriptRoot+'=/_/src'),('/out:'+(Join-Path $out $spec.dll)))
$argsList+=$references|ForEach-Object {'/reference:'+$_}
$argsList+=$spec.sources|ForEach-Object {Join-Path $PSScriptRoot $_}
foreach($resource in $spec.resources){
 $file=Join-Path $PSScriptRoot $resource.path
 if(!(Test-Path -LiteralPath $file)){throw "Authored geometry resource missing: $file"}
 $argsList+='/resource:'+$file+','+$resource.name
}
& $Compiler @argsList
if($LASTEXITCODE -ne 0){throw 'Build failed'}
foreach($name in @('README.md','THIRD_PARTY_NOTICES.md','AI_ASSISTANCE.md','CHANGELOG.md','RELEASE_NOTES.md','QA.md','meta.json')){
 Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $out -Force
}
if(Test-Path (Join-Path $PSScriptRoot 'LICENSE')){Copy-Item (Join-Path $PSScriptRoot 'LICENSE') $out -Force}
$paints=Join-Path $PSScriptRoot 'assets/fs20-paints/BuiltinPaints'
$paintTarget=Join-Path $out 'BuiltinPaints'
New-Item -ItemType Directory -Path $paintTarget -Force|Out-Null
Get-ChildItem -LiteralPath $paints -File|Where-Object {$_.Extension-eq'.bundle'-or$_.Name-eq'catalog.json'}|ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $paintTarget -Force}
Get-FileHash (Join-Path $out $spec.dll) -Algorithm SHA256
