param([switch]$LocalIdentity)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$target = if ($LocalIdentity) { 'GameIPv6.exe' } else { 'AppIPv6.exe' }
$identity = if ($LocalIdentity) { '/define:LOCAL_IDENTITY' } else { '/define:PUBLIC_IDENTITY' }
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:net.ico $identity "/out:$target" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll Gate.cs Meter.cs Dashboard.cs Groups.cs /r:System.Management.dll Preference.cs Layout.cs Feedback.cs Options.cs Download.cs Fields.cs
if($LASTEXITCODE){throw 'Build failed'}
