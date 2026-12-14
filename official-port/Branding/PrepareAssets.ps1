param([Parameter(Mandatory=$true)][string]$LogoPath,[Parameter(Mandatory=$true)][string]$AvatarPath)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$destination=Join-Path $root 'upstream/Plain Craft Launcher 2/Images/Branding'
$source=[System.Drawing.Image]::FromFile((Resolve-Path -LiteralPath $LogoPath))
function EncodePng([int]$size){
    $bitmap=[System.Drawing.Bitmap]::new($size,$size,[System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics=[System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.InterpolationMode=[System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.Clear([System.Drawing.Color]::Transparent)
    $graphics.DrawImage($source,0,0,$size,$size)
    $stream=[System.IO.MemoryStream]::new()
    $bitmap.Save($stream,[System.Drawing.Imaging.ImageFormat]::Png)
    $bytes=$stream.ToArray()
    $stream.Dispose();$graphics.Dispose();$bitmap.Dispose()
    return ,$bytes
}
try {
    [System.IO.File]::WriteAllBytes((Join-Path $destination 'JimmCL.png'),(EncodePng 256))
    $frames=@(16,24,32,48,64,128,256)|ForEach-Object { @{Size=$_;Data=(EncodePng $_)} }
    $icon=[System.IO.File]::Create((Join-Path $destination 'JimmCL.ico'))
    $writer=[System.IO.BinaryWriter]::new($icon)
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$frames.Count)
    $offset=6+16*$frames.Count
    foreach($frame in $frames){$dimension=if($frame.Size -eq 256){0}else{$frame.Size};$writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([byte]0);$writer.Write([byte]0);$writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$frame.Data.Length);$writer.Write([uint32]$offset);$offset+=$frame.Data.Length}
    foreach($frame in $frames){$writer.Write([byte[]]$frame.Data)}
    $writer.Dispose();$icon.Dispose()
    Copy-Item -LiteralPath $AvatarPath -Destination (Join-Path $destination 'Developer.jpg') -Force
    Copy-Item -LiteralPath (Join-Path $destination 'JimmCL.png') -Destination (Join-Path $root 'assets/jimmcl-logo.png') -Force
}finally{$source.Dispose()}
