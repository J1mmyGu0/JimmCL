param(
    [Parameter(Mandatory=$true)][string]$OriginalExe,
    [string]$OutputExe = "$PSScriptRoot/../成品/PCL-CE-Mod修复版/PCL-CE-2.15.1-modfix.1.exe",
    [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
& $Dotnet run --project "$PSScriptRoot/Patcher" -- patch $OriginalExe $OutputExe
if ($LASTEXITCODE -ne 0) { throw 'CE repair build failed' }
Get-FileHash -LiteralPath $OutputExe -Algorithm SHA256
