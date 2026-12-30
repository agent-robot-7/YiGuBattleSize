[CmdletBinding()]
param(
    [string]$Game = 'E:\software\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$Module = (Join-Path $PSScriptRoot 'Modules\YiGuBattleSize')
)
$ErrorActionPreference = 'Stop'
$Game = (Resolve-Path -LiteralPath $Game).Path
$Module = (Resolve-Path -LiteralPath $Module).Path
$client = 'bin\Win64_Shipping_Client'
$bin = Join-Path $Game $client
$mods = Join-Path $Game 'Modules'
$yi = Join-Path $mods "YiGuThreeKingdoms\$client"
$moduleBin = Join-Path $Module $client
$harmony = Join-Path (Split-Path (Split-Path $Game)) "workshop\content\261550\2859188632\$client"
if (-not (Test-Path -LiteralPath "$harmony\0Harmony.dll")) {
    $harmony = Join-Path $mods "Bannerlord.Harmony\$client"
}
$butter = Join-Path $mods "Bannerlord.ButterLib\$client"
$dirs = @($moduleBin,$bin,$yi,$harmony,$butter)
foreach ($dependency in 'Bannerlord.UIExtenderEx','Bannerlord.MBOptionScreen','Native','SandBox','SandBoxCore','StoryMode','CustomBattle') {
    $dirs += Join-Path $mods "$dependency\$client"
}
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$framework = Split-Path $compiler
$references = @("$harmony\0Harmony.dll","$butter\Serilog.dll","$framework\netstandard.dll","$framework\System.ValueTuple.dll")

$references+=@("$moduleBin\YiGuBattleSize.dll","$mods\Bannerlord.MBOptionScreen\$client\MCMv5.dll","$bin\Newtonsoft.Json.dll","$bin\System.Numerics.Vectors.dll")
foreach ($name in 'MountAndBlade','Library','Engine','DotNet','Localization','Core','SaveSystem','ObjectSystem','InputSystem','ScreenSystem','NavigationSystem','CampaignSystem'){
 $references+=Join-Path $bin "TaleWorlds.$name.dll"
}
$references+=@("$mods\SandBox\$client\SandBox.dll")
$out=Join-Path $PSScriptRoot '.checks\size'
[void][IO.Directory]::CreateDirectory($out)
$exe=Join-Path $out 'SizeChecks.exe'
$options=@('/nologo','/codepage:65001','/utf8output','/platform:x64','/target:exe','/main:Entry',"/out:$exe")
$options+=@($references|ForEach-Object {"/reference:$_"})
& $compiler @options "$PSScriptRoot\tests\SettingsChecks.cs" "$PSScriptRoot\tests\GuardChecks.cs" "$PSScriptRoot\tests\SizeChecks.cs" "$PSScriptRoot\tests\CheckLive.cs" "$PSScriptRoot\tests\PoolChecks.cs"
if($LASTEXITCODE -ne 0){throw 'Test compilation failed'}
Push-Location -LiteralPath $out
try{
 & $exe @dirs
 if($LASTEXITCODE -ne 0){throw 'Mission tests failed'}
}finally{Pop-Location}
& "$PSScriptRoot\CheckSettings.ps1" -Game $Game -Module $Module
& "$PSScriptRoot\CheckGuard.ps1" -Game $Game -Module $Module
