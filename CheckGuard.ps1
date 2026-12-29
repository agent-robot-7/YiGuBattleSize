[CmdletBinding()]
param(
    [string]$Game = ([IO.Path]::Combine([Environment]::GetFolderPath("ProgramFilesX86"), "Steam\steamapps\common\Mount & Blade II Bannerlord")),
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
$required = @($compiler,"$yi\YiGu.ThreeKingdoms.dll","$Module\SubModule.xml","$moduleBin\YiGuBattleSize.dll",
    "$mods\Bannerlord.MBOptionScreen\$client\MCMv5.dll","$bin\TaleWorlds.ModuleManager.dll","$bin\TaleWorlds.MountAndBlade.dll")
foreach ($file in ($references + $required)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing dependency $file" }
}
$manifest = [xml](Get-Content -LiteralPath "$mods\YiGuThreeKingdoms\SubModule.xml" -Raw -Encoding utf8)
if (($manifest.Module.Version.value -replace '[vV\s]', '') -ne '0.3.1.0') {
    throw 'These conflict checks target YiGu 0.3.1.0.'
}
$out = Join-Path $PSScriptRoot '.checks\guard'
[void][IO.Directory]::CreateDirectory($out)
$exe = Join-Path $out 'BattleSizeGuardChecks.exe'
$options = @('/nologo','/codepage:65001','/utf8output','/platform:x64','/target:exe',"/out:$exe")
$options += @($references | ForEach-Object { "/reference:$_" })
& $compiler @options "$PSScriptRoot\tests\GuardChecks.cs"
if ($LASTEXITCODE -ne 0) { throw 'Guard check compilation failed.' }
# Keep the test process and any runtime-relative file access out of the game folder.
Push-Location -LiteralPath $out
try {
    & $exe @dirs
    if ($LASTEXITCODE -ne 0) { throw 'YiGu guard checks failed.' }
} finally {
    Pop-Location
}
