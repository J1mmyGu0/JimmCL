param(
    [Parameter(Mandatory=$true)][string]$OriginalExe,
    [string]$OutputExe = "$PSScriptRoot/../成品/PCL-CE-Mod修复版/PCL-CE-2.15.1-modfix.2.exe",
    [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$references=Join-Path $PSScriptRoot '.build/original'
& $Dotnet run --project "$PSScriptRoot/Patcher" -- extract $OriginalExe $references
if ($LASTEXITCODE -ne 0) { throw 'Original CE extraction failed' }
& $Dotnet build "$PSScriptRoot/Runtime" -c Release "-p:OriginalCeDirectory=$references" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Runtime build failed' }
& $Dotnet run --project "$PSScriptRoot/Patcher" -- patch $OriginalExe $OutputExe "$PSScriptRoot/Runtime/bin/Release/net10.0-windows/PCL.CeRepair.Runtime.dll"
if ($LASTEXITCODE -ne 0) { throw 'CE repair build failed' }
Get-FileHash -LiteralPath $OutputExe -Algorithm SHA256
