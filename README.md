# GameIPv6 · 应用 IPv6 助手

在 Windows 上按应用查看 IPv4 和 IPv6 收发量，选择连接方式。适合检查浏览器、游戏下载器和其他桌面程序的网络使用情况。

## 复制给 AI Agent 一键安装

把下面整段发给能操作你电脑的 AI Agent，例如 Codex 或 DeepSeek Harness。

```text
请在我的 Windows 电脑上安装「应用 IPv6 助手」GameIPv6。
项目地址 https://github.com/shixiaomingmiao/GameIPv6

第一步必须先问我「你想把应用 IPv6 助手安装在哪个文件夹？」并等待我回复。
在我确定安装位置之前，不要下载、编译、安装或创建文件。不要替我选择盘符。
如果我只给了盘符或公共目录，请告诉我拟使用的 GameIPv6 子目录并确认完整路径。

确认后请完成以下工作。
1. 检查 Windows x64、.NET Framework 4.8 和系统 C# 编译器是否可用。
2. 从上述 GitHub 仓库获取默认分支的源码，使用新的临时目录。优先使用 git clone，没有 Git 时可下载 GitHub 的源码 ZIP。
3. 阅读 README.md、build.ps1 和 install.ps1。检查安装目录和桌面快捷方式，遇到同名文件或已有安装先问我，不覆盖、不删除。
4. 用 PowerShell 运行仓库中的 install.ps1，将我确认的完整路径作为 -InstallDir 参数传入。创建桌面快捷方式。如需管理员授权由我确认，不要关闭系统安全功能。
5. 核对编译结果和安装文件的 SHA-256，检查桌面快捷方式指向正确，启动程序确认主界面正常。保持所有应用不限制，不要更改我的代理、VPN、DNS 或开机启动项。
6. 完成后只告诉我安装位置、快捷方式和首次使用方法。若失败，说明原因和已完成的步骤。
```

也可以手动安装。在解压后的项目根目录打开 PowerShell，执行下面的命令，按提示输入专用空文件夹的完整路径。

```powershell
.\install.ps1
```

安装脚本会在本机编译、校验文件并创建桌面快捷方式。传入 -NoShortcut 可以跳过快捷方式。卸载时先退出助手，再移除安装目录里的 GameIPv6.exe、net.ico 和对应快捷方式。

## 从源码运行

在 Windows 11 x64 上安装 .NET Framework 4.8 后，在项目根目录用 PowerShell 运行以下命令。无需额外 NuGet 包。

    .\build.ps1
    .\GameIPv6.exe

普通权限可预览应用列表。启用流量监测和连接控制时，点击「管理员模式」并确认 Windows 提示。

1. 点「添加应用」，搜索程序或浏览本地 EXE。全选只作用于当前搜索结果。
2. 单击行选中应用。用复选框或 Ctrl 多选，点组名前的箭头展开组件。
3. 选择「不限制」「仅 IPv4」「仅 IPv6」或「优先 IPv6」。已有连接可能需要重开应用才能反映新模式。
4. 选「不限制」或退出助手以撤销临时规则。切换网络保留当前模式，重启后默认不限制。

## 工作方式和限制

- 仅 IPv4 和仅 IPv6 使用 Windows Filtering Platform 动态会话限制另一地址族的非回环连接。在不支持该协议的网络中，应用可能无法联网。
- 优先 IPv6 通过本机 DNS 事件和近期 IPv6 收包识别双栈节点。仅在最近 5 秒收到对应 IPv6 数据时，短暂限制同一域名 IPv4 地址的 80 和 443 端口新连接。DNS 记录最多保留 60 秒。撤销后由应用自行重试。
- 加密 DNS、代理和共享 IP 可能影响识别。工具不提供协议转换，也不能保证应用完全避免 IPv4。
- 统计基于 Windows ETW，按 PID 合并 TCP 和 UDP 收发量。节点按近 30 秒远端 IP 去重。统计从本次运行开始，不能用作运营商账单。
- 应用路径保存在当前用户的注册表 Software\GameIPv6 下。将程序移出列表不会卸载对应应用。

## 开发

Dashboard.cs 是主窗体和入口。Groups.cs 管理分组、选择和批量控制。Gate.cs 管理 WFP 规则，Meter.cs 负责 ETW 事件，Preference.cs 负责双栈目标匹配。Badge.cs 可重新生成 net.ico。

运行 build.ps1 编译主程序。需要准备集成测试时运行以下命令。

    .\build-tests.ps1
    Start-Process .\GameIPv6.exe -ArgumentList '--verify' -Wait

界面集成测试依赖本机已安装的 Edge、Steam 和米哈游启动器组件。管理员模式会额外测试临时过滤规则。独立探针 Test.cs 和 Probe.cs 手动启动时会连接公共 DNS 服务用于诊断，常规构建不会运行它们。

