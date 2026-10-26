# CCUT AutoRecover · 校园网自动恢复

面向 Windows 与 Ubuntu 的校园网 Dr.COM 网页认证恢复工具。正常联网时等待系统通知，持续离线时退避重试。

- **Windows 10/11**：图形账号设置、Wi-Fi 自动连接、登录自启、托盘控制和卸载。
- **Ubuntu 无桌面版**：通过命令安装、设置账号密码、管理网络名单、暂停和卸载；支持路由器 NAT 后的认证，不主动切换 Wi-Fi。详见 [Ubuntu 使用说明](ubuntu/README.md)。

[Windows 安装包](https://github.com/WQuan0717/CCUT-AutoRecover/releases/tag/v1.1.0) · [Ubuntu 安装包](https://github.com/WQuan0717/CCUT-AutoRecover/releases/tag/ubuntu-v1.0.1) · [源码](https://github.com/WQuan0717/CCUT-AutoRecover)

这是独立源码项目；Windows 安装后的配置仍保存在 `%LOCALAPPDATA%\CCUT-AutoLogin`，与原版本兼容。Ubuntu 默认使用 `~/.config/ccut-autologin`。仓库不保存使用者的学号、密码、网卡配置或实验室机器信息。下文介绍 Windows 版，Ubuntu 的安装与管理命令见其独立说明。

双击 **CCUT-AutoRecover-Setup-1.1.0.exe** 即可安装，可从本仓库 Releases 下载；自行构建的文件位于 `dist` 目录。安装窗口可以设置学号、校园网密码、物理无线网卡和校园网 Wi-Fi 名单；不在学校或尚未连接校园网时也能安装。已有账号时密码框留空可保留原密码，更换账号必须同时填写密码。

工具默认支持已保存的 `CCUT-5G`、`CCUT-STU5G` 无线配置，共用本机加密保存的校园网账号。新 Wi-Fi 名称可在设置窗口按每行一个继续添加。请先用 Windows 手动连接新 Wi-Fi 一次，以保存无线配置；设置窗口中的密码是网页认证密码，不是 Wi-Fi 的接入密码。

安装完成后，从开始菜单的“CCUT 校园网自动恢复 → 账号与设置”、桌面快捷方式（可选），或托盘右键菜单进入设置。系统的“已安装的应用”及开始菜单提供卸载入口。按当前 Windows 用户安装，通常无需管理员权限；若以前的任务由管理员创建导致权限不足，请使用同一 Windows 用户提升权限后重试。卸载会删除程序、账号密码及安装目录中的加密备份，保留 Windows 的 Wi-Fi 配置。

安装包只包含程序文件，不包含此电脑的账号密码、配置、网卡标识、日志或诊断资料。每次构建生成 SHA-256 校验文件。程序未签名。升级会备份旧文件与加密凭据，任务配置失败时尝试回退；暂停状态、手动切网保护及原任务禁用状态会保留。

已连接名单中的任意校园网时保留当前连接，不在两个校园网之间来回切换。需要恢复连接时，优先选择扫描到的校园网；Windows 限制扫描时，逐次尝试名单内已保存的配置，避免一直尝试一个不可用的名称。

## 行为规则

| 情况 | 行为 |
|---|---|
| 当前手机、有线、其他 Wi-Fi 或校园网可以上网 | 保持当前网络，联网稳定 30 秒后不再安排检测 |
| 开机或唤醒 | 给系统约 20/15 秒恢复网络，再判断是否需要校园网兜底 |
| 明确手动断开校园网，或手动选择其他 Wi-Fi | 保护 5 分钟；期间不抢回校园网。其他网络正常联网时持续保持它 |
| 保护期结束后仍无网 | 恢复自动连接校园网和认证 |
| 不明原因断开校园网 | 留出 60 秒操作时间，然后根据实际联网状态决定恢复 |
| 校园网信号消失、连接失败、认证入口不可用 | 离线期间按 30、60、120、300 秒逐渐放缓重试，之后最多每 5 分钟一次 |
| 校园网/认证入口恢复 | 有效恢复事件可以提前触发；自动完成连接和认证 |
| 手动关闭 Wi-Fi、飞行模式、托盘暂停 | 停止自动连接和恢复，不自行打开 Wi-Fi |
| 明确账号密码错误、账号停用、欠费或验证码 | 停止自动提交并提示处理；在修正后用托盘立即重试 |
| 临时服务器或传输故障 | 不因累计三次就永久停止；按退避间隔继续等待恢复 |
| 校园网直连正常，但实际应用出口仍不通 | 标记联网/代理故障，不重复校园网认证 |

手动行为以 Windows 无线连接日志判断，原因不明确时采用短保护期。程序自己的自动连接不算用户手动选择。新的手动操作会取消旧的工作；提交认证前再次核对网卡、来源 IP 和授权操作标记。

## 后台与操作

`Campus.Controller.exe` 是无窗口的轻量监听进程，正常联网时休眠等待 Windows 网络通知，不每分钟启动脚本或发出检测请求。只有发生网络事件或离线恢复时才检测；认证需要时短暂调用 PowerShell。状态稳定后取消全部恢复计时。

托盘图标右键提供 **暂停自动恢复**、**立即尝试校园网**、**账号与设置**、**查看状态与日志** 和 **退出本次运行**。暂停状态会保存，重启后仍暂停；“立即尝试校园网”是明确的人工指令，可解除暂停和手动保护，并尝试校园网。退出本次运行后，后续系统触发可再次启动；永久关闭请卸载。

- **Setup.cmd**：安装或修改账号密码。
- **Check.cmd**：只读检查当前校园网认证状态，不提交账号密码。
- **Retry.cmd**：通知监听器立即尝试校园网，也可从托盘操作。
- **Uninstall.cmd**：停止任务、移除自动启动并删除保存的账号密码。
- 安装目录：`%LOCALAPPDATA%\CCUT-AutoLogin`。
- 恢复日志：安装目录内的 `recovery.log`。
- 当前状态：安装目录内的 `runtime-status.json`，包括检查次数和下次检查时间；正常联网时下次检查时间为空。

## 网络和凭据

整体联网检测走当前应用出口，兼容 sing-box TUN。校园网认证固定走配置的无线接口，目前支持 `10.243.*` / `10.243.255.254` 和 `10.73.*` / `10.73.127.254` 两组地址与网关，保存在 `config.json` 的 `Networks` 配置。提交前核对 `http://222.28.211.100/` 的 Dr.COM 表单和来源 IP。不会修改 sing-box、手机网络、默认路由或 Wi-Fi 无线开关。

密码使用 Windows DPAPI 加密，绑定当前 Windows 用户和本机。POST 内容经标准输入传递，不放在命令行或临时文件；日志不记录密码或响应正文。传输协议使用学校现有 HTTP 认证接口。

Windows 限制位置相关无线 API 时，程序可以读取无线开关和接口状态，但不能读取 SSID/扫描列表。此时只尝试已保存的指定校园网配置，由 Windows 判断是否在范围内；不会修改定位权限。联网时不会因此尝试连接校园网。

## 验证和限制

六类使用情景及暂停、关闭 Wi-Fi、错误账号、代理故障等边界，以及多校园网名单、连接保留、不可见时轮换尝试和两个网段识别，已通过 46 项测试。认证表单、请求绑定、表单编码、任务配置等既有测试亦已通过。支持 `CCUT-5G` 与 `CCUT-STU5G` 的已保存无线配置。模拟测试不等同于真实校园网故障，重新连接、休眠恢复和学校长时间故障仍需实际使用观察。

正常联网期间依赖 Windows 事件。如果网络静默失效、Windows 也未发出任何通知，工具可能直到下一次网络事件才发现；可从托盘立即重试。故障期间最长重试间隔 5 分钟，因此无恢复通知时可能需要等待接近 5 分钟。检测两处独立联网目标可降低误判，但目标同时不可用时仍可能误判。

需要 Windows 10/11、Windows PowerShell 5.1、自带 curl 和 .NET Framework；不需要额外运行时。源码为 `Campus.Policy.cs`、`Campus.Configuration.cs`、`Campus.Native.cs`、`Campus.Controller.cs` 和 `Campus.Auth.ps1`。`Build-Controller.ps1` 构建监听器，`Test-Recovery.ps1` 运行状态转换测试。

## 从源码构建

使用 Windows 自带的 **Windows PowerShell 5.1**，不要用 PowerShell 7 运行构建脚本：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Package.ps1
```

构建使用系统 .NET Framework 编译器，输出 `dist/CCUT-AutoRecover-Setup-1.1.0.exe` 和 SHA-256 校验文件，无需安装额外运行时或 SDK。

## 测试

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Recovery.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Campus.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Runner.ps1
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\Test-Package.ps1
```

测试使用假账号、临时目录、环回 HTTP 服务和显式模拟的系统接口，不需要提交真实校园网认证。若机器上已有安装，安装包测试还会核对其任务定义与账号配置未被改变。

`Upgrade-PreserveSettings.ps1 -Payload <已校验的安装包解压目录>` 用于保留原账号和配置的升级；普通用户直接双击安装包即可。开发注意事项见 [CONTRIBUTING.md](CONTRIBUTING.md)。
