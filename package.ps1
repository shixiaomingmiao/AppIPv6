$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
.\build.ps1
.\build-tests.ps1
.\DownloadTests.exe
if($LASTEXITCODE){throw 'download tests failed'}
$out=New-Item -ItemType Directory -Force bin\v2.0.0
$setup=Join-Path $out.FullName 'IPv6Tool-Setup-v2.0.0.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:net.ico "/out:$setup" /resource:IPv6Tool.exe,IPv6Tool.exe /resource:net.ico,net.ico /r:Microsoft.CSharp.dll Setup.cs
if($LASTEXITCODE){throw 'setup build failed'}
$p=Start-Process $setup -ArgumentList '--test' -Wait -PassThru -WindowStyle Hidden
if($p.ExitCode){throw 'setup test failed'}
$zip=Join-Path $out.FullName 'IPv6Tool-v2.0.0-win-x64.zip'
Compress-Archive -Path IPv6Tool.exe,net.ico,README.md -DestinationPath $zip -Force
Get-FileHash -LiteralPath $setup,$zip | ForEach-Object {$_.Hash.ToLower()+'  '+[IO.Path]::GetFileName($_.Path)} | Set-Content (Join-Path $out.FullName SHA256SUMS.txt) -Encoding ascii
