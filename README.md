# AppIPv6 · 应用 IPv6 助手

在 Windows 上按应用查看 IPv4 和 IPv6 收发量，选择连接方式。适合检查浏览器、游戏下载器和其他桌面程序的网络使用情况。

## 复制给 AI Agent 一键安装

把下面整段发给能操作你电脑的 AI Agent，例如 Codex 或 DeepSeek Harness。

```text
请帮我安装 https://github.com/shixiaomingmiao/AppIPv6 并创建桌面快捷方式。
运行仓库的 install.ps1，用 -InstallDir 指定我提供的目录，未指定时使用 "$env:LOCALAPPDATA\Programs\AppIPv6"。安装后验证程序能正常启动。
```

也可以手动安装。在解压后的项目根目录打开 PowerShell，执行下面的命令，按提示输入专用空文件夹的完整路径。

```powershell
.\install.ps1
```

安装脚本会在本机编译、校验文件并创建桌面快捷方式。传入 -NoShortcut 可以跳过快捷方式。卸载时先退出助手，再移除安装目录里的 AppIPv6.exe、net.ico 和对应快捷方式。

## 从源码运行

在 Windows 11 x64 上安装 .NET Framework 4.8 后，在项目根目录用 PowerShell 运行以下命令。无需额外 NuGet 包。

    .\build.ps1
    .\AppIPv6.exe

普通权限可预览应用列表。启用流量监测和连接控制时，点击「管理员模式」并确认 Windows 提示。

1. 点「添加应用」，搜索程序或浏览本地 EXE。全选只作用于当前搜索结果。
2. 单击行选中应用。用复选框或 Ctrl 多选，点组名前的箭头展开组件。
3. 选择「不限制」「仅 IPv4」「仅 IPv6」或「智能切换」。已有连接可能需要重开应用才能反映新模式。
4. 选「不限制」或退出助手以撤销临时规则。切换网络保留当前模式，重启后默认不限制。

## 工作方式和限制

- 仅 IPv4 和仅 IPv6 使用 Windows Filtering Platform 动态会话限制另一地址族的非回环连接。在不支持该协议的网络中，应用可能无法联网。
- 智能切换只考虑公网 TCP 80/443 的入站数据。Steam 及其网页组件仅匹配已知下载域名。其他程序匹配已知下载节点，或按同一 IP 和端口连续 5 秒每秒至少 1 MiB、累计接收至少 20 MiB 两个条件之一识别大流量。识别到共享 IP、登录域名或无法匹配 DNS 时保留原连接方式。
- 匹配后，若近期没有对应 IPv6 收包，会重新解析该域名，确认原 IPv4 仍匹配，并尝试连接最多两个公网 IPv6 的相同 TCP 端口。探测只建连，不发送应用数据。验证成功才临时限制这个程序在该 IPv4 和端口的新 TCP 连接，排除回环和重授权。没有收到 IPv6 数据时约 4 秒解除，失败冷却 10 分钟。规则有独立的 6 秒续期保护。应用自行决定重试。不会把已有 IPv4 连接迁移到 IPv6。
- 点击节点数查看智能切换详情。大流量域名学习仅保留在当前进程内，最长 24 小时。DNS 映射最长 120 秒。切网清除地址与临时规则。默认不启动限制。以管理员权限加 --steam-smart 启动可为已添加的 steam.exe 和 steamwebhelper.exe 开启智能切换。
- 加密 DNS、代理和共享 IP 可能影响识别。工具不提供协议转换，也不能保证应用完全避免 IPv4。
- 统计基于 Windows ETW，按 PID 合并 TCP 和 UDP 收发量。节点按近 30 秒远端 IP 去重。统计从本次运行开始，不能用作运营商账单。
- 应用路径保存在当前用户的注册表 Software\AppIPv6 下。将程序移出列表不会卸载对应应用。

## 开发

Dashboard.cs 是主窗体和入口。Groups.cs 管理分组、选择和批量控制。Gate.cs 管理 WFP 规则，Meter.cs 负责 ETW 事件，Preference.cs 负责双栈目标匹配。Badge.cs 可重新生成 net.ico。

运行 build.ps1 编译主程序。需要准备集成测试时运行以下命令。

    .\build-tests.ps1
    Start-Process .\AppIPv6.exe -ArgumentList '--verify' -Wait

界面集成测试依赖本机已安装的 Edge、Steam 和米哈游启动器组件。管理员模式会额外测试临时过滤规则。独立探针 Test.cs 和 Probe.cs 手动启动时会连接公共 DNS 服务用于诊断，常规构建不会运行它们。
