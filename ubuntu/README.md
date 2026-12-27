# CCUT AutoRecover Ubuntu 命令行版

无须图形桌面、浏览器或 VNC。通过 NetworkManager 的网络事件判断认证是否失效，必要时自动登录校园网；联网正常时等待事件，故障时按 30、60、120、300 秒退避重试。

适用于 Ubuntu 22.04 及之后版本、Python 3.10+，且网络已由 NetworkManager 管理。依赖系统已有的 `curl`、`nmcli`、`dbus-monitor`、`stdbuf`、`systemctl` 和 `systemd-analyze`，没有 pip 依赖。不会自动安装依赖或更换网络管理器。

[下载 Ubuntu 安装包](https://github.com/WQuan0717/CCUT-AutoRecover/releases/tag/ubuntu-v1.0.1)

> 校园网认证使用 HTTP，账号和密码传输时没有 HTTPS 保护。请仅添加可信网络。凭据文件未加密，勿上传凭据、配置或原始日志。

## 安装

先通过 SSH 登录 Ubuntu，以普通用户运行，不要对安装命令使用 `sudo`：

```bash
tar -xzf CCUT-AutoRecover-Ubuntu-1.0.1.tar.gz
cd ccut-autorecover-ubuntu-1.0.1

# 查看网卡名称；以下 wlan0 只是示例，请换成你的实际网卡。
python3 ccut_cli.py interfaces
./install.sh --interface wlan0

# 设置学号和校园网认证密码；密码不回显，需输入两遍。
~/.local/bin/ccut-autologin configure
~/.local/bin/ccut-autologin status
```

也可从 Git 源码安装：`python3 ubuntu/ccut_cli.py install --interface wlan0`。如果只有一张 Wi-Fi 网卡，可以省略 `--interface`。未连接校园网也可以先安装。

首次安装先启用用户服务的自启，设置凭据后才启动认证后台。再次执行安装会更新程序并保留已有账号、配置、网络名单、暂停状态和自启禁用状态。程序升级前会备份代码与配置；凭据不会包含在发行包或代码备份中。

如果 `~/.local/bin` 已在 `PATH` 中，后续命令可直接写成 `ccut-autologin`；否则继续使用上面的完整路径。

## 命令

| 命令 | 用途 |
|---|---|
| `configure` | 交互式修改学号和密码；运行中的服务会刷新凭据 |
| `configure --username 学号` | 预填账号，密码仍通过终端提示输入 |
| `interfaces` | 查看 NetworkManager 管理的设备 |
| `interface` / `interface wlan0` | 查看 / 修改绑定网卡 |
| `networks list` | 查看允许提交认证的连接名单 |
| `status` | 查看服务、自启、linger、暂停和最近检查状态；不发起联网检测 |
| `check` | 只读检测网络及认证页，不提交账号密码 |
| `pause` / `resume` | 暂停 / 恢复自动认证；暂停会跨重启保存 |
| `start` / `stop` | 启动 / 停止当前后台运行 |
| `enable` / `disable` | 开启 / 关闭以后登录或开机时的自动启动 |
| `logs --lines 50` | 查看最近 50 行服务日志 |
| `uninstall` | 移除程序与自启，保留账号配置供以后重装 |
| `uninstall --purge` | 同时删除账号密码、配置、状态和备份 |

`disable` 不会停止正在运行的服务；彻底停用可先 `stop` 再 `disable`。`resume` 不会启动已停止的服务，此时另运行 `start`。卸载默认要求确认；脚本中可显式加 `--yes`。

## 添加其他校园网或实验室路由器

默认名单包含 `CCUT-5G` 和 `CCUT-STU5G`，允许校园网网关 `10.73.127.254` 和 `10.243.255.254`。名单中的名称是 **NetworkManager 连接配置名称**，可能与 SSID 不同：

```bash
nmcli -f NAME,UUID,TYPE connection show
nmcli -f GENERAL.CONNECTION,GENERAL.CON-UUID,IP4.GATEWAY device show wlan0

# 普通校园网；同名条目会更新，重复 --gateway 可配置多个网关。
~/.local/bin/ccut-autologin networks add \
  --name 'CCUT-5G' --gateway 10.73.127.254 --gateway 10.243.255.254

# 经过实验室路由器时，请填写自己实际的名称、网关和连接 UUID。
# 下面均为示例值，不是预置的实验室网络。
~/.local/bin/ccut-autologin networks add \
  --name 'Lab-WiFi' --gateway 192.168.50.1 \
  --uuid 11111111-2222-3333-4444-555555555555

~/.local/bin/ccut-autologin networks remove --name 'Lab-WiFi'
```

配置 UUID 后，以 UUID 匹配连接，同时仍核对网关。支持路由器 NAT：认证页面看到的校园网地址可以不同于 Ubuntu 的局域网地址。认证仅发往固定的 CCUT Dr.COM 地址，并在提交前再次检查网络上下文。

本工具负责已连接网络的认证，**不主动切换 Wi-Fi**；无线网络的自动连接与重连仍由 NetworkManager 负责。切换到名单外的网络时，不提交校园网账号。

## 无人登录时开机运行

用户服务是否能在无人登录时启动，取决于 systemd 的 linger 设置：

```bash
loginctl show-user "$USER" -p Linger
```

如果显示 `Linger=no`，安装仍可完成，服务会在登录后运行。确实需要无人登录开机启动时，由你或管理员执行一次：

```bash
sudo loginctl enable-linger "$USER"
```

安装、升级和卸载命令不会自行改变 linger；它也可能被同一用户的其他服务使用。

## 账号保存方式

密码只通过交互式终端输入，不支持 `--password` 参数，也不从管道读密码。远程执行配置时，可先登录 SSH，或使用带终端的 `ssh -t 主机 '~/.local/bin/ccut-autologin configure'`。

凭据目录权限为 `700`，`credential.json` 权限为 `600`，systemd 使用 `LoadCredential` 提供运行时副本。**这是文件权限保护，不是 Windows DPAPI 加密**；不要把文件提交到 Git 或分享给其他人。日志只记录状态，不记录密码、认证请求体或网页正文。

默认路径：

- 命令：`~/.local/bin/ccut-autologin`
- 程序：`~/.local/lib/ccut-autologin/`
- 配置与凭据：`~/.config/ccut-autologin/`
- 状态与代码配置备份：`~/.local/state/ccut-autologin/`
- 用户服务：`~/.config/systemd/user/ccut-autologin.service`

自定义 `XDG_CONFIG_HOME` / `XDG_STATE_HOME` 时，安装生成的服务会记录对应目录；后续管理命令需保持相同的环境。凭据路径不可包含空白、引号或反斜线，安装前会检查。

## 构建与测试

从 Git 源码目录，在 Linux 上执行：

```bash
cd ubuntu
python3 -m unittest -v test_ccut_autologin test_cli
python3 build_package.py
```

可选的真实 systemd 凭据加载回归测试：`CCUT_SYSTEMD_TEST=1 python3 -m unittest -v test_systemd_credentials`。它创建随机名称的临时用户单元，仅加载合成凭据，并在结束后移除测试单元，不操作校园网服务。

输出位于 `ubuntu/dist/`，包含 `.tar.gz` 与 SHA-256 校验文件。安装包只从四个源文件的固定名单构建，不收集账号、配置或运行日志。管理测试显式注入临时目录与模拟的 systemd 接口，不操作测试机器上的真实用户服务；网络测试只访问环回 HTTP 服务。

正常联网期间依赖系统网络事件。若校园网上游静默失效且 NetworkManager 没有发出通知，可能要等下一次网络事件，或由用户运行 `check` / `resume` 才会发现。
