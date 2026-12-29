[CmdletBinding()]
param(
    [string]$Game = ([IO.Path]::Combine([Environment]::GetFolderPath("ProgramFilesX86"), "Steam\steamapps\common\Mount & Blade II Bannerlord")),
    [string]$Module = (Join-Path $PSScriptRoot 'Modules\YiGuBattleSize')
)
$ErrorActionPreference = 'Stop'
$client = 'bin\Win64_Shipping_Client'
$moduleBin = (Resolve-Path -LiteralPath (Join-Path $Module $client)).Path
$bin = Join-Path $Game $client
$mcm = Join-Path $Game "Modules\Bannerlord.MBOptionScreen\$client"
$harmony = Join-Path (Split-Path (Split-Path $Game)) "workshop\content\261550\2859188632\$client"
if (-not (Test-Path -LiteralPath "$harmony\0Harmony.dll")) {
    $harmony = Join-Path $Game "Modules\Bannerlord.Harmony\$client"
}
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$out = Join-Path $PSScriptRoot '.checks\settings'
$exe = Join-Path $out 'SettingsChecks.exe'
$refs = @("$moduleBin\YiGuBattleSize.dll","$mcm\MCMv5.dll","$fx\netstandard.dll","$bin\Newtonsoft.Json.dll")
foreach ($path in $refs) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing dependency $path" }
}
[void][IO.Directory]::CreateDirectory($out)
$argsForBuild = @('/nologo','/codepage:65001','/utf8output','/platform:x64','/target:exe',"/out:$exe")
$argsForBuild += $refs | ForEach-Object { "/reference:$_" }
& "$fx\csc.exe" @argsForBuild "$PSScriptRoot\tests\SettingsChecks.cs"
if ($LASTEXITCODE -ne 0) { throw 'Settings test compilation failed.' }

# Separate processes keep the missing-assembly check isolated from MCM discovery.
& $exe offline $moduleBin $bin
if ($LASTEXITCODE -ne 0) { throw 'Standalone defaults check failed.' }
& $exe menu $moduleBin $bin $mcm $harmony
if ($LASTEXITCODE -ne 0) { throw 'MCM settings check failed.' }
