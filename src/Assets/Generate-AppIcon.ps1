param([string]$OutputPath = (Join-Path $PSScriptRoot 'app.ico'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
function Color([string]$hex) { [Drawing.ColorTranslator]::FromHtml($hex) }
function Pen([string]$hex,[single]$width) {
    $p = New-Object Drawing.Pen ((Color $hex),$width)
    $p.StartCap = [Drawing.Drawing2D.LineCap]::Round
    $p.EndCap = [Drawing.Drawing2D.LineCap]::Round
    return $p
}
function Rounded([single]$x,[single]$y,[single]$w,[single]$h,[single]$r) {
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2*$r
    $path.AddArc($x,$y,$d,$d,180,90)
    $path.AddArc(($x+$w-$d),$y,$d,$d,270,90)
    $path.AddArc(($x+$w-$d),($y+$h-$d),$d,$d,0,90)
    $path.AddArc($x,($y+$h-$d),$d,$d,90,90)
    $path.CloseFigure()
    return ,$path
}
$sizes = @(32,16,24,48,64,128,256)
$frames = @()
foreach ($size in $sizes) {
    $bitmap = New-Object Drawing.Bitmap ($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([Drawing.Color]::Transparent)
    $g.ScaleTransform(($size/256.0),($size/256.0))
    $shape=Rounded 7 7 242 242 53
    $fill=New-Object Drawing.SolidBrush (Color '#171923')
    $g.FillPath($fill,$shape)
    $outline=Pen '#88749f' 8
    $g.DrawPath($outline,$shape)
    $track=Pen '#46536a' 19
    $g.DrawArc($track,43,42,170,170,140,260)
    $blue=Pen '#4da9ff' 19
    $green=Pen '#2dd3a9' 19
    $g.DrawArc($blue,43,42,170,170,140,122)
    $g.DrawArc($green,43,42,170,170,278,122)
    $needle=Pen '#f0edf5' 12
    $g.DrawLine($needle,128,128,177,79)
    $dot=New-Object Drawing.SolidBrush (Color '#f0edf5')
    $g.FillEllipse($dot,116,116,24,24)
    $g.DrawLine($blue,77,189,115,189)
    $g.DrawLine($blue,101,176,115,189)
    $g.DrawLine($blue,101,202,115,189)
    $g.DrawLine($green,179,189,141,189)
    $g.DrawLine($green,155,176,141,189)
    $g.DrawLine($green,155,202,141,189)
    $stream=New-Object IO.MemoryStream
    $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $frames+=,@{Size=$size;Data=$stream.ToArray()}
    $stream.Dispose();$g.Dispose();$bitmap.Dispose()
    foreach($obj in @($shape,$fill,$outline,$track,$blue,$green,$needle,$dot)){$obj.Dispose()}
}
$writer=New-Object IO.BinaryWriter ([IO.File]::Create($OutputPath))
try {
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$frames.Count)
    $offset=6+16*$frames.Count
    foreach($frame in $frames){
        $n=if($frame.Size -eq 256){0}else{$frame.Size}
        $writer.Write([byte]$n);$writer.Write([byte]$n);$writer.Write([byte]0);$writer.Write([byte]0)
        $writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$frame.Data.Length);$writer.Write([uint32]$offset)
        $offset+=$frame.Data.Length
    }
    foreach($frame in $frames){$writer.Write([byte[]]$frame.Data)}
} finally {$writer.Dispose()}
