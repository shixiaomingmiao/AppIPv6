$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:net.ico /out:GameIPv6.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll Gate.cs Meter.cs Dashboard.cs Groups.cs Preference.cs
if($LASTEXITCODE){throw 'Build failed'}




