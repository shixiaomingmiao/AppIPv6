$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$target='IPv6Tool.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:net.ico "/out:$target" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll Gate.cs Meter.cs Dashboard.cs Groups.cs /r:System.Management.dll Preference.cs Layout.cs Feedback.cs Options.cs Download.cs DownloadsUI.cs /r:System.Security.dll /r:System.Web.Extensions.dll Fields.cs
if($LASTEXITCODE){throw 'Build failed'}
