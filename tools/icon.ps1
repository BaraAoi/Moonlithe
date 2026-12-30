$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$bmp=[System.Drawing.Bitmap]::new(128,128)
$g=[System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode='AntiAlias'
$g.Clear([System.Drawing.Color]::Transparent)
$back=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(24,22,44))
$lilac=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(186,163,255))
$g.FillEllipse($back,0,0,128,128)
$g.FillEllipse($lilac,20,19,88,88)
$g.FillEllipse($back,46,8,72,72)
$star = [System.Drawing.PointF[]]@([System.Drawing.PointF]::new(82,20),[System.Drawing.PointF]::new(88,40),[System.Drawing.PointF]::new(106,46),[System.Drawing.PointF]::new(88,52),[System.Drawing.PointF]::new(82,71),[System.Drawing.PointF]::new(76,52),[System.Drawing.PointF]::new(58,46),[System.Drawing.PointF]::new(76,40))
$g.FillPolygon([System.Drawing.Brushes]::White,$star)
$out=[System.IO.File]::Create((Join-Path $PSScriptRoot '../src/Moonlithe.ico'))
try { [System.Drawing.Icon]::FromHandle($bmp.GetHicon()).Save($out) } finally { $out.Dispose(); $g.Dispose(); $bmp.Dispose() }
