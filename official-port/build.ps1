param([string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    $base=Join-Path $root 'official-base'
    if(-not (Test-Path -LiteralPath (Join-Path $base 'Plain Craft Launcher 2.exe'))){
        New-Item -ItemType Directory -Force $base | Out-Null
        Expand-Archive -LiteralPath (Join-Path $root 'upstream\最新正式版.zip') -DestinationPath $base
    }
    & $Dotnet build 'upstream\PCLCS\PCLCS.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Dependency build failed'}
    & $Dotnet build 'official-port\Runtime\ThemePort.Runtime.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Theme helper build failed'}
    & $Dotnet build 'official-port\Patcher\Patcher.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Patcher build failed'}
    $delivery=Join-Path $root '成品\PCL主题移植版-v2'
    New-Item -ItemType Directory -Force $delivery | Out-Null
    & $Dotnet 'official-port\Patcher\bin\Release\net10.0\Patcher.dll' (Join-Path $base 'Plain Craft Launcher 2.exe') 'official-port\Runtime\bin\Release\net48\ThemePort.Runtime.dll' (Join-Path $delivery 'Plain Craft Launcher 2.exe')
    if($LASTEXITCODE -ne 0){throw 'Official binary patch failed'}
    Copy-Item -LiteralPath 'official-port\Runtime\bin\Release\net48\ThemePort.Runtime.dll' -Destination $delivery -Force
    Copy-Item -LiteralPath 'upstream\LICENCE' -Destination $delivery -Force
} finally {Pop-Location}
