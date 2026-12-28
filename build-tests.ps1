$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /platform:x64 /out:MeterTest.exe Gate.cs Meter.cs Preference.cs Probe.cs
if ($LASTEXITCODE) { throw "MeterTest build failed" }
& $csc /nologo /target:winexe /platform:x64 /out:IPv6Tool-Test.exe Gate.cs Test.cs
if ($LASTEXITCODE) { throw "Gate test build failed" }
& $csc /nologo /target:exe /platform:x64 /out:DownloadTests.exe /r:IPv6Tool.exe DownloadTests.cs
if ($LASTEXITCODE) { throw "Download tests build failed" }
