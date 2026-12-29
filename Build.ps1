param([string]$Game=([IO.Path]::Combine([Environment]::GetFolderPath("ProgramFilesX86"), "Steam\steamapps\common\Mount & Blade II Bannerlord")),[switch]$Test)
$ErrorActionPreference='Stop'
$client='bin\Win64_Shipping_Client'
$mods=Join-Path $Game 'Modules'
$bin=Join-Path $Game $client
$harm=Join-Path (Split-Path (Split-Path $Game)) "workshop\content\261550\2859188632\$client"
if(-not(Test-Path -LiteralPath "$harm\0Harmony.dll")){$harm=Join-Path $mods "Bannerlord.Harmony\$client"}
$compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out=Join-Path $PSScriptRoot "Modules\YiGuBattleSize\$client"
[void][IO.Directory]::CreateDirectory($out)
$refs=@("$harm\0Harmony.dll","$mods\Bannerlord.MBOptionScreen\$client\MCMv5.dll","$(Split-Path $compiler)\netstandard.dll","$(Split-Path $compiler)\System.ValueTuple.dll","$bin\System.Numerics.Vectors.dll")
foreach ($name in 'MountAndBlade','Library','Engine','DotNet','Localization','Core','SaveSystem','ObjectSystem','InputSystem','ScreenSystem','NavigationSystem'){
 $refs+=Join-Path $bin "TaleWorlds.$name.dll"
}
$options=@('/nologo','/codepage:65001','/utf8output','/optimize+','/target:library','/platform:x64',"/out:$out\YiGuBattleSize.dll")
$options+=@($refs|ForEach-Object {"/reference:$_"})
$options+=@(Get-ChildItem -LiteralPath "$PSScriptRoot\src" -File -Filter '*.cs'|ForEach-Object FullName)
& $compiler @options
if($LASTEXITCODE -ne 0){throw 'Build failed'}
Write-Output "Built $out\YiGuBattleSize.dll"
if($Test){& "$PSScriptRoot\Test.ps1" -Game $Game}
