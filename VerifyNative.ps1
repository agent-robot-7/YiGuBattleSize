[CmdletBinding()]
param(
    [string]$Game = 'E:\software\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$Python = 'python'
)
$ErrorActionPreference='Stop'
$native=Join-Path $Game 'bin\Win64_Shipping_Client\TaleWorlds.Native.dll'
$fields=Join-Path $PSScriptRoot '.checks\size\pool-check.tsv'
if(-not (Test-Path -LiteralPath $fields -PathType Leaf)){throw 'Run Test.ps1 first.'}
& $Python -u "$PSScriptRoot\tests\native_slots.py" $native $fields
if ($LASTEXITCODE -ne 0){throw 'Native mission indexing verification failed.'}
& $Python -u "$PSScriptRoot\tests\animation_pages.py" $native "$PSScriptRoot\.checks\size\mapping-check.tsv"
if ($LASTEXITCODE -ne 0){throw 'Native animation map verification failed.'}
