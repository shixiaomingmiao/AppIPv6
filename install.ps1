[CmdletBinding()]
param(
    [Parameter(Mandatory=$true,HelpMessage="请选择用于安装 GameIPv6 的本地文件夹")]
    [ValidateNotNullOrEmpty()][string]$InstallDir,
    [switch]$NoShortcut
)
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitOperatingSystem -or $env:OS -ne 'Windows_NT') { throw 'Requires Windows x64' }
if ($InstallDir -notmatch '^[a-zA-Z]:[\\/]') { throw 'Please specify an absolute local path.' }
$folder = [IO.Path]::GetFullPath($InstallDir)
if ($folder -eq [IO.Path]::GetPathRoot($folder)) { throw '请使用专用文件夹，不能直接安装在盘符根目录。' }
$exe = Join-Path $folder 'GameIPv6.exe'
if ((Test-Path -LiteralPath $folder) -and (Get-ChildItem -LiteralPath $folder -Force | Select-Object -First 1)) { throw '目录非空，请选择新的专用文件夹。' }
$linkPath = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) '应用 IPv6 助手.lnk'
if (!$NoShortcut -and (Test-Path -LiteralPath $linkPath)) { throw '已有同名快捷方式。如需保留请使用 -NoShortcut。' }
& (Join-Path $PSScriptRoot 'build.ps1')
[void][IO.Directory]::CreateDirectory($folder)
foreach ($file in 'GameIPv6.exe','net.ico') {
    $src = Join-Path $PSScriptRoot $file
    $dst = Join-Path $folder $file
    [IO.File]::Copy($src,$dst,$false)
    if ((Get-FileHash -LiteralPath $src).Hash -ne (Get-FileHash -LiteralPath $dst).Hash) { throw "校验失败 $file" }
}
if (!$NoShortcut) {
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($linkPath)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $folder
    $link.IconLocation = (Join-Path $folder 'net.ico') + ',0'
    $link.Save()
}
Write-Output "安装完成 $exe"
