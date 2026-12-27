<p align="center"><img src="assets/campus.png" width="96" alt="CCUT 自动恢复，校门与无线信号"></p>

<h1 align="center">CCUT AutoRecover · 校园网自动恢复</h1>

<p align="center">连接校园 Wi-Fi、完成 Dr.COM 网页认证，断网后按需重试。<br>正在用手机热点或有线网络时，保留当前连接。</p>

<p align="center">
  <a href="https://github.com/WQuan0717/CCUT-AutoRecover/releases/tag/v1.3.0">Windows 1.3.0</a> ·
  <a href="https://github.com/WQuan0717/CCUT-AutoRecover/releases/tag/ubuntu-v1.0.1">Ubuntu 1.0.1</a> ·
  <a href="ubuntu/README.md">Ubuntu 使用说明</a> ·
  <a href="CONTRIBUTING.md">开发与测试</a>
</p>

| 运行状态 | 托盘菜单 |
| :---: | :---: |
| <img src="docs/images/status.png" width="500" alt="校园网在线，显示目标网络、检查次数和下次检查时机"> | <img src="docs/images/tray.png" width="248" alt="从托盘查看状态、检查连接、暂停或打开设置"> |

这是为长春工业大学校园网环境开发的个人工具。正常上网时，程序在后台等待系统通知。电脑唤醒、网络改变或认证失效时，它会判断是否需要恢复校园网。离线时间较长时，重试间隔逐步延长。连接稳定后停止定时检查。

**最常用的两个操作**　左键单击托盘图标查看状态，右键单击快速暂停、恢复、切换网络或修改设置。关闭状态窗口后，托盘继续运行。

## 选择版本

| 平台 | 下载 | 适合的场景 |
| --- | --- | --- |
| Windows 10 / 11 | [下载 1.3.0 安装包](https://github.com/WQuan0717/CCUT-AutoRecover/releases/download/v1.3.0/CCUT-AutoRecover-Setup-1.3.0.exe) · [SHA-256 校验文件](https://github.com/WQuan0717/CCUT-AutoRecover/releases/download/v1.3.0/CCUT-AutoRecover-Setup-1.3.0.exe.sha256) | 笔记本在校园网、手机热点和网线之间切换，需要自动连接与托盘控制 |
| Ubuntu 22.04 及以上 | [命令行版](https://github.com/WQuan0717/CCUT-AutoRecover/releases/tag/ubuntu-v1.0.1) · [安装和管理](ubuntu/README.md) | 通过 SSH 管理无桌面主机。使用 NetworkManager 事件，支持路由器 NAT 后的认证，不主动切换 Wi-Fi |

[历史版本](https://github.com/WQuan0717/CCUT-AutoRecover/releases)

> 校园网认证使用 HTTP，账号和密码传输时没有 HTTPS 保护。请在可信的校园网络中使用独立密码。反馈问题时请隐去账号、地址和网络名称，勿上传安装目录。

## 首次使用

### 1. 准备 Wi-Fi

在 Windows 中手动连接一次打算使用的校园 Wi-Fi，让系统保存无线配置。默认名称为 `CCUT-5G` 和 `CCUT-STU5G`。可以先在校外安装，回到学校后再完成首次无线连接。

### 2. 安装并填写账号

运行 **CCUT-AutoRecover-Setup-1.3.0.exe**。按当前 Windows 用户安装。安装包没有数字签名，可以在下载目录用 PowerShell 计算摘要，与发布页提供的校验文件核对。

```powershell
Get-FileHash .\CCUT-AutoRecover-Setup-1.3.0.exe -Algorithm SHA256
Get-Content .\CCUT-AutoRecover-Setup-1.3.0.exe.sha256
```

| 首次安装 | 已有账号 |
| :---: | :---: |
| ![首次安装表单](docs/images/setup.png) | ![账号与设置，使用演示账号](docs/images/settings.png) |

| 设置项 | 填写方法 |
| --- | --- |
| 学号或校园网账号 | 填写平时在校园网网页认证时使用的账号 |
| 校园网密码 | 填写网页认证密码。可用眼睛按钮临时查看刚输入的内容，窗口失去焦点时会重新遮挡 |
| 无线网卡 | 选择实际连接校园 Wi-Fi 的物理网卡。更换 USB 网卡后记得重新选择 |
| 校园网 Wi-Fi 名称 | 每行一个，注意大小写。只填写自己的校园网络，手机热点和家中网络无需添加 |
| 创建桌面设置快捷方式 | 按需勾选。也可从开始菜单或托盘进入设置 |

点击「安装并启用」。安装后程序会在当前用户登录 Windows 时启动。右下角如果没有看到校门图标，先展开任务栏隐藏图标。

### 3. 确认工作状态

左键单击图标，查看状态窗口上方的说明。刚启动时会给系统留出联网时间，网络稳定后「下次检查」显示「网络变化时」。**目标网络列出允许自动连接的 Wi-Fi，当前连接情况请看窗口上方。** 打开状态窗口只读取已有状态。点击「账号与设置」会直接打开设置窗口，程序在后台读取物理无线网卡。确认网卡后即可保存。

## Windows 1.3.0

在运行概况中打开「网络诊断」，查看当前无线连接、校园网关、系统 DNS、校园出口、互联网探测结果，以及手动代理和常见隧道网卡的提示。系统 DNS 只探测一个域名。网关可能禁用 ICMP，探测失败不能单独证明网络已断开。隧道名称仅供参考。该操作不扫描无线网络、不尝试重连、不提交账号密码，不写入网络设置。

| 选择暂停时长 | 手动诊断（模拟数据） |
| :---: | :---: |
| ![暂停时长](docs/images/pause-menu.png) | ![诊断](docs/images/diagnose.png) |

应用配色跟随 Windows 应用主题。短时断网静默恢复，持续离线满 5 分钟后在下一次自动检查时提醒一次，恢复或暂停后重置。明确的账号或无线权限问题仍会及时提示。

<img src="docs/images/night.png" width="500" alt="深色运行概况">

## 托盘与日常操作

| 当前可用的是其他网络 | 等待校园网恢复 |
| :---: | :---: |
| ![保留当前网络，可手动改连校园网](docs/images/other.png) | ![等待校园网络出现和重试倒计时](docs/images/waiting.png) |

| 操作 | 结果 |
| --- | --- |
| 左键单击、双击，或点击右键菜单顶部 | 打开同一个状态窗口。按 Esc 或关闭窗口可返回后台 |
| 检查连接 | 已经连接校园网时，立即按现有规则检查联网情况 |
| 改连校园网 | 正在用其他可用网络或处于手动切网保护期时，先请你确认。切换可能中断正在使用的网络 |
| 尝试校园网 | 离线时主动发起一次恢复。检查期间、暂停时或 Wi-Fi 关闭时按钮不可用 |
| 暂停自动连接 | 取消正在等待的恢复操作，保持当前网络。可选 15 分钟、1 小时、直到程序下次启动或直到手动恢复。定时暂停在重启后继续计时，睡眠期间到期则在唤醒时恢复 |
| 恢复自动连接 | 重新启用自动恢复并安排检查 |
| 账号与设置 | 修改账号、网卡或网络名单。账号不变时密码留空可沿用已保存的密码 |
| 打开运行日志 | 用系统默认应用打开本机的 `recovery.log` |
| 退出本次运行 | 确认后退出当前程序。登录、唤醒或后续系统事件仍可能重新启动它。希望持续停用时请选择暂停 |

| 已暂停 | 暂停时的菜单 |
| :---: | :---: |
| <img src="docs/images/paused.png" width="500" alt="暂停后保持当前网络，可以随时恢复"> | <img src="docs/images/tray-paused.png" width="248" alt="暂停时重试不可用，显示恢复自动连接"> |

图标上的暂停标记表示自动恢复已暂停，感叹号表示账号、网络出口或无线权限需要检查。截图均由真实 Windows 窗体配合模拟状态生成，示例账号和网卡不对应个人配置。

## 什么时候会自动连接

- **当前网络可用**　继续使用手机热点、网线或已有 Wi-Fi。名单中的任意一个校园网已连接时，优先保留它。
- **刚启动或刚唤醒**　监听器启动后约 20 秒、收到唤醒通知后约 15 秒再检查，避免与系统自动连接同时动作。
- **主动断开或换网**　识别到手动断开校园网、选择其他 Wi-Fi 时，会留出约 5 分钟保护期。断开原因不明确时先等约 60 秒。其他网络持续可用时，保护期结束也会继续使用。
- **校园网不可用**　重试间隔通常按 30、60、120、300 秒递增，之后最长每 5 分钟一次。系统报告网络变化时可以提前检查。连接稳定约 30 秒后停止定时重试。
- **认证失败**　暂时的网络或服务器错误会重试。明确的账号、密码、欠费或验证码问题会暂停自动提交，等待手动处理。两次认证提交之间有冷却时间。
- **Wi-Fi 已关闭**　尊重无线开关和飞行模式。程序不会自行打开 Wi-Fi，也不会修改路由、代理或定位权限。

## 常见问题

| 现象 | 可以先做什么 |
| --- | --- |
| 换了校园 Wi-Fi 名称后连不上 | 在 Windows 中先连接一次，再到「账号与设置」逐行补全名称。多个名称共用同一个认证账号 |
| Wi-Fi 已连接，网页仍打不开 | 查看状态窗口。若在等待认证服务，稍后再试。若提示检查账号，在网页确认账号状态，再修改设置并重试 |
| 开启 TUN 后提示网络出口异常 | 检查代理节点、分流规则及应用联网情况。校园网直连正常而应用出口异常时，程序会避免重复认证 |
| 提示需要无线访问权限 | 检查 Windows 定位和桌面应用访问权限。系统只限制扫描时，程序可尝试已保存的校园网配置，判断是否在范围内由 Windows 完成 |
| 明明断网却没有立刻重试 | 正常联网时依赖系统事件。静默故障可能要等下一条通知，也可以在托盘主动检查 |
| 看不到托盘图标 | 先查看隐藏图标。若已退出，可在安装目录直接运行 `Campus.Controller.exe`。如果处于暂停状态，选择「恢复自动连接」 |
| 更新账号后仍无法保存 | 确认当前 Windows 用户和原安装用户一致。仅在原任务需要更高权限时，使用同一用户以管理员身份运行安装程序 |

### 查看本机状态

在资源管理器地址栏输入 `%LOCALAPPDATA%\CCUT-AutoLogin` 即可打开安装目录。也可以运行以下只读命令。

```powershell
$dir = Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin'
Get-Content (Join-Path $dir 'runtime-status.json') -Raw | ConvertFrom-Json
Get-Content (Join-Path $dir 'recovery.log') -Tail 20 -Encoding UTF8
```

`Check.cmd` 只检查认证状态。**`Retry.cmd` 和开始菜单的「立即尝试校园网」是明确的人工重试指令**，会解除暂停和手动切网保护。一般操作建议用托盘菜单，方便先确认当前状态。

## 更新、备份和卸载

1. 升级前下载并核对新版本。使用原来的 Windows 账号直接运行安装包，无需先卸载。同一校园账号的密码框可留空，换账号时需重新输入。
2. 安装会备份即将替换的文件。设置保存失败时程序会尝试恢复。保留升级脚本为 `Upgrade-PreserveSettings.ps1 -Payload <已校验的解包目录>`，适合维护现有安装。
3. 卸载可从系统「已安装的应用」、开始菜单或安装目录的 `Uninstall.cmd` 进入。确认后删除程序、任务、保存的凭据和安装目录内的备份。Windows 已保存的 Wi-Fi 配置会保留。

### 数据与适用范围

- `config.json` 保存网卡、Wi-Fi 名单和认证网络配置。默认识别 `10.243.*` 与 `10.243.255.254`、`10.73.*` 与 `10.73.127.254` 两组网段与网关。其他学校或认证系统需要另外适配。
- `credential.xml` 中的密码由 Windows 当前用户加密保存。认证使用学校现有的 HTTP 接口，传输过程没有 HTTPS 加密。程序会在提交前重新核对无线接口、来源地址和 Dr.COM 表单。
- `recovery-state.json` 保存恢复策略的状态，`runtime-status.json` 记录本次检查次数及下次检查时间。日志可能包含网络名称。排查问题时请隐去个人信息，不要分享凭据文件、配置、认证票据或备份目录。
- 联网检测使用两个独立目标。如果两个目标都无法访问，检测结果可能与个别应用的实际情况不同。

## 从源码构建

Windows 版使用系统自带的 Windows PowerShell 5.1、.NET Framework 编译器和 curl。在仓库根目录执行以下命令，无需另装 .NET SDK。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Package.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Interface.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Recovery.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Campus.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Runner.ps1
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\Test-Package.ps1
```

构建结果位于 `dist/`，包括单文件安装包和 SHA-256 摘要。测试使用演示账号、独立目录、环回服务和模拟的系统接口。网络恢复测试模拟状态变化，真实校园网故障、切换地点和睡眠唤醒仍需结合实际环境验证。

| 源文件 | 负责的功能 |
| --- | --- |
| `Campus.Controller.cs`、`Campus.Policy.cs` | 系统事件、恢复时机、暂停和重试 |
| `Campus.Configuration.cs`、`Campus.Native.cs` | 网络名单、无线接口与网段判断 |
| `Campus.Editor.cs`、`Campus.Art.cs`、`Campus.Visuals.cs` | 图标、校园插画、状态窗口、设置与托盘 |
| `Campus.Setup.ps1`、`Campus.Install.psm1`、`Campus.Package.cs` | 用户设置、安装事务、快捷方式与卸载 |
| `Campus.Auth.ps1`、`Campus.Core.psm1` | 认证检查和提交 |
| [ubuntu/](ubuntu/README.md) | 无桌面环境的服务与命令行工具 |

修改图标后运行 `Build-Icon.ps1` 重新生成九种尺寸的 ICO 和 PNG。界面截图由 `Test-Interface.ps1` 在默认与系统缩放下生成。更多约定见 [CONTRIBUTING.md](CONTRIBUTING.md)。
