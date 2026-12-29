param([string]$Dotnet='dotnet', [string]$ArtifactsPath)
$ErrorActionPreference='Stop'
$commit='827f9a387edb6b54df53ed1edc0c1e07504c7b93'
$relative = 'Plain Craft Launcher 2/Resources/Help.zip'
$expected = '88DE9C0D7A981A3885B404BBDD6592C516B13219D81F2C5D77D72CB83B42DD9D'
$destination = Join-Path $PSScriptRoot "upstream/$relative"
if (Test-Path -LiteralPath $destination) {
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $expected) {
        throw "Unexpected upstream input. Remove it to download a verified copy of $relative"
    }
} else {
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
$buildArgs = @('build', (Join-Path $PSScriptRoot 'desktop/JimmCL.Desktop.csproj'), '-c', 'Release')
if ($ArtifactsPath) { $buildArgs += @('--artifacts-path', $ArtifactsPath) }
& $Dotnet @buildArgs
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
