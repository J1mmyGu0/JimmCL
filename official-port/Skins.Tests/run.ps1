param([string]$Dotnet='dotnet', [switch]$Live)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Push-Location $root
try {
    & $Dotnet build official-port/Skins.Tests -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Skin tests did not compile'}
    $hostDirectory=Join-Path $PSScriptRoot 'bin/Release/net48'
    Copy-Item -LiteralPath (Join-Path $root '成品/JimmCL/JimmCL.exe') -Destination (Join-Path $hostDirectory 'Plain Craft Launcher 2.exe') -Force
    $arguments=@()
    if($Live){$arguments+='--live'}
    & (Join-Path $hostDirectory 'Skins.Tests.exe') @arguments
    if($LASTEXITCODE -ne 0){throw 'Skin tests failed'}
} finally {Pop-Location}
