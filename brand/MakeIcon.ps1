# Generate a multi-resolution icon from the paths in the Scribe mark.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
[xml]$svg=Get-Content "$PSScriptRoot\Scribe.svg" -Raw
$frames=foreach($size in 16,20,24,32,40,48,64,128,256){
    $visual=New-Object Windows.Media.DrawingVisual
    $ctx=$visual.RenderOpen()
    $ctx.PushTransform([Windows.Media.ScaleTransform]::new($size/64,$size/64))
    $ctx.DrawRoundedRectangle([Windows.Media.Brush]$svg.svg.rect.fill,$null,[Windows.Rect]::new(0,0,64,64),16,16)
    foreach($shape in $svg.svg.path){
        $ctx.DrawGeometry([Windows.Media.Brush]$shape.fill,$null,[Windows.Media.Geometry]::Parse($shape.d))
    }
    $ctx.Pop()
    $ctx.Close()
    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png=New-Object Windows.Media.Imaging.PngBitmapEncoder
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream=New-Object IO.MemoryStream
    $png.Save($stream)
    [pscustomobject]@{Size=$size;Bytes=$stream.ToArray()}
    $stream.Dispose()
}
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\..\Scribe.ico"))
try {
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$frames.Count)
    $offset=6+16*$frames.Count
    foreach($frame in $frames){
        $writer.Write([byte]($frame.Size%256));$writer.Write([byte]($frame.Size%256))
        $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
        $writer.Write([int]$frame.Bytes.Length);$writer.Write([int]$offset)
        $offset+=$frame.Bytes.Length
    }
    foreach($frame in $frames){$writer.Write([byte[]]$frame.Bytes)}
} finally {$writer.Dispose()}
