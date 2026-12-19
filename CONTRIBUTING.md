# 开发约定

Windows 版请在 Windows PowerShell 5.1 中构建和测试；不需要另外安装 .NET SDK。

```powershell
.\Build-Package.ps1
.\Test-Interface.ps1
.\Test-Recovery.ps1
.\Test-Campus.ps1
.\Test-Runner.ps1
.\Test-Package.ps1
```

Windows 界面由 `Campus.Visuals.cs` 和 `Campus.Art.cs` 共同绘制。修改图标后先运行 `.\Build-Icon.ps1` 重新生成 `assets/campus.ico` 和 PNG。安装包与控制器均使用同一个图标文件。修改界面后运行 `.\Test-Interface.ps1`，检查 `dist/preview` 和 `dist/preview-native` 中的界面截图。确认文字、按钮和托盘在两种缩放下都完整，再将使用模拟账号的截图更新到 `docs/images/`。禁止使用真实个人配置截图。

Ubuntu 版在 `ubuntu/` 目录，要求 Linux、Python 3.10+ 和已有的 NetworkManager 环境。测试服务操作必须显式注入 `Manager(paths, system)` 的模拟接口，不能指向当前用户正在使用的服务。

```bash
cd ubuntu
python3 -m unittest -v test_ccut_autologin test_cli
python3 build_package.py
```

测试使用合成账号和临时目录。安装事务测试必须通过 `Install-CampusSettings -Platform` 显式注入模拟接口，不得用真实任务计划、运行中的控制器、注册表或当前安装目录代替测试环境。不要为了测试主动注销校园网、切换用户网络或修改定位权限。

正常联网时依赖网络事件；只有离线恢复时使用退避重试。任何修改都应继续尊重用户的暂停、关闭 Wi-Fi 和手动切网行为。向认证接口提交前必须重新核对网卡、来源地址与认证页面。

不要提交真实学号、密码、`credential.xml`、个人 `config.json`、运行日志、诊断资料、安装备份或部署记录。构建产物默认忽略，安装包通过 GitHub Releases 提供。PowerShell 中文源码保留 UTF-8 BOM，以兼容 Windows PowerShell 5.1。
