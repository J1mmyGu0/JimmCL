param([string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$commit='827f9a387edb6b54df53ed1edc0c1e07504c7b93'
$inputs=@('最新正式版.zip','Plain Craft Launcher 2/Resources/Help.zip')
foreach($relative in $inputs){
    $destination=Join-Path $PSScriptRoot "upstream/$relative"
    if(Test-Path -LiteralPath $destination){continue}
    $encoded=($relative.Split('/') | ForEach-Object {[Uri]::EscapeDataString($_)}) -join '/'
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
    Invoke-WebRequest -Uri "https://raw.githubusercontent.com/Meloong-Git/PCL/$commit/$encoded" -OutFile $destination
}
& (Join-Path $PSScriptRoot 'official-port/build.ps1') -Dotnet $Dotnet
