# 开发约定

项目为 Windows 10/11 的校园网连接与网页认证恢复工具。请在 Windows PowerShell 5.1 中构建和测试；不需要另外安装 .NET SDK。

```powershell
.\Build-Package.ps1
.\Test-Recovery.ps1
.\Test-Campus.ps1
.\Test-Runner.ps1
.\Test-Package.ps1
```

测试使用合成账号和临时目录。安装事务测试必须通过 `Install-CampusSettings -Platform` 显式注入模拟接口，不得用真实任务计划、运行中的控制器、注册表或当前安装目录代替测试环境。不要为了测试主动注销校园网、切换用户网络或修改定位权限。

正常联网时依赖网络事件；只有离线恢复时使用退避重试。任何修改都应继续尊重用户的暂停、关闭 Wi-Fi 和手动切网行为。向认证接口提交前必须重新核对网卡、来源地址与认证页面。

不要提交真实学号、密码、`credential.xml`、个人 `config.json`、运行日志、诊断资料、安装备份或部署记录。构建产物默认忽略，安装包通过 GitHub Releases 提供。PowerShell 中文源码保留 UTF-8 BOM，以兼容 Windows PowerShell 5.1。
