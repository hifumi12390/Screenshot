param([string]$Name,[int]$W,[int]$H,[string]$Mode,[string]$Points)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$b=New-Object System.Drawing.Bitmap((Join-Path (Join-Path $PSScriptRoot 'Captures') $Name))
try {
 if($b.Width -ne $W -or $b.Height -ne $H){throw "Unexpected dimensions $($b.Width)x$($b.Height)"}
 function TestPixel([int]$x,[int]$y,[string]$Expected){$v=$b.GetPixel($x,$y);$rgb=('{0:x2}{1:x2}{2:x2}{3:x2}' -f $v.A,$v.R,$v.G,$v.B);if($rgb -ne $Expected){throw "Pixel ($x,$y) expected $Expected, actual $rgb"}}
 if($Mode -eq 'freeform'){TestPixel 20 20 'ff24be76';TestPixel ($W-4) ($H-4) '00000000'}
 elseif($Mode -eq 'fullscreen'){foreach($point in $Points.Split(';')){$xy=$point.Split(',');TestPixel ([int]$xy[0]) ([int]$xy[1]) 'ff24be76'}}
 else{TestPixel ([int]($W/2)) ([int]($H/2)) 'ff24be76'}
 "PASS $Mode $($b.Width)x$($b.Height) pixels"
}finally{$b.Dispose()}
