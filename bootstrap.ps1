param([string]$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$commit='827f9a387edb6b54df53ed1edc0c1e07504c7b93'
$inputs=@{
    '最新正式版.zip'='623C792932081849186E5CB36473127F9C5C29ED292D99D6F3EA8E23A4CC7D4D'
    'Plain Craft Launcher 2/Resources/Help.zip'='88DE9C0D7A981A3885B404BBDD6592C516B13219D81F2C5D77D72CB83B42DD9D'
}
foreach($relative in $inputs.Keys){
    $destination=Join-Path $PSScriptRoot "upstream/$relative"
    $expected=$inputs[$relative]
    if(Test-Path -LiteralPath $destination){
        if((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $expected){
            throw "Unexpected upstream input; remove it to download a verified copy: $relative"
        }
        continue
    }
    $encoded=($relative.Split('/') | ForEach-Object {[Uri]::EscapeDataString($_)}) -join '/'
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
    $partial="$destination.download"
    try {
        Invoke-WebRequest -UseBasicParsing -Uri "https://raw.githubusercontent.com/Meloong-Git/PCL/$commit/$encoded" -OutFile $partial
        if((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $expected){
            throw "Upstream input checksum mismatch: $relative"
        }
        Move-Item -LiteralPath $partial -Destination $destination -Force
    } finally {
        if(Test-Path -LiteralPath $partial){ Remove-Item -LiteralPath $partial -Force -ErrorAction SilentlyContinue }
    }
}
& (Join-Path $PSScriptRoot 'official-port/build.ps1') -Dotnet $Dotnet
if($LASTEXITCODE -ne 0){throw 'Launcher build failed'}
