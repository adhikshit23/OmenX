param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$fx=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
Add-Type -AssemblyName System.Drawing
$bitmap=[Drawing.Bitmap]::new(64,64)
$draw=[Drawing.Graphics]::FromImage($bitmap)
$draw.SmoothingMode='AntiAlias'
$draw.FillEllipse([Drawing.Brushes]::Black,0,0,64,64)
$mint=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(103,242,197))
$points=[Drawing.Point[]]@((8,32),(31,9),(41,19),(34,26),(31,23),(22,32),(31,41),(48,24),(55,31),(31,55) | ForEach-Object {[Drawing.Point]::new($_[0],$_[1])})
$draw.FillPolygon($mint,$points)
$draw.FillEllipse($mint,28,28,8,8)
$icon=[Drawing.Icon]::FromHandle($bitmap.GetHicon())
$stream=[IO.File]::Create("$PSScriptRoot\OmenX.ico")
$icon.Save($stream)
$stream.Dispose()
$icon.Dispose()
$draw.Dispose()
$bitmap.Dispose()
$mint.Dispose()
$src=@('App.cs','Resident.cs','Session.cs','Studio.cs','Firmware.cs','Controls.cs','Telemetry.cs','Cooling.cs','Visuals.cs','BatteryGpu.cs','Overlay.cs','FanBridge.cs','CoreSensor.cs','PowerProfiles.cs','NvidiaPower.cs')
if(!$Test){New-Item -ItemType Directory -Force dist | Out-Null}
$options=@('/target:winexe','/out:dist\OmenX.exe')
if($Test){
    $options=@('/target:exe','/main:Tests','/out:diagnostics\RunTests.exe')
    $src+='diagnostics\Tests.cs'
}
& "$fx\csc.exe" /nologo /optimize+ /platform:x64 /win32icon:OmenX.ico /resource:Dashboard.xaml,Dashboard.xaml /r:System.ServiceModel.dll "/r:$env:windir\SysWOW64\XtuCommon.dll" "/r:$env:windir\SysWOW64\XtuInterface.dll" /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xaml.dll "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\PresentationCore.dll" @options @src
if ($LASTEXITCODE -ne 0) {throw 'Compilation failed'}
if ($Test) {
    & '.\diagnostics\RunTests.exe'
    if ($LASTEXITCODE -ne 0) {throw 'Tests failed'}
}
} finally { Pop-Location }
