# CodexQuota

在 Windows 任务栏看 Codex 剩余额度。悬停看倒计时，单击看各周期的详情。

[**下载 Windows 安装包 · v1.4.1**](https://github.com/PatrickStarVv/CodexQuota/releases/download/v1.4.1/CodexQuota-Setup-v1.4.1.exe) · [最新版说明](https://github.com/PatrickStarVv/CodexQuota/releases/latest) · [反馈问题](https://github.com/PatrickStarVv/CodexQuota/issues)

| PRO 示例 | PLUS 示例 |
| :---: | :---: |
| ![PRO 每周剩余 91%](https://raw.githubusercontent.com/PatrickStarVv/CodexQuota/d7630cab3213dece33f98f50f9a0348b55e584a8/preview.png) | ![PLUS 5 小时剩余 69%，每周剩余 18%](preview-plus.png) |

## 使用

需要 Windows、.NET Framework 4.8 和已用 ChatGPT 账号登录的 Codex 桌面版。开发与测试环境为 Windows 11 x64。安装包未签名。

1. 下载并运行 `CodexQuota-Setup-v1.4.1.exe`。默认安装到 `D:\CodexQuota`，没有 D 盘时使用当前用户的本地应用目录。
2. 如果数字藏在任务栏的折叠菜单里，把它拖到时钟旁。托盘显示剩余百分比，有多个周期时取较低值。剩余 25% 及以下变为琥珀色，10% 及以下变红。
3. 单击数字可调整刷新间隔，默认每 5 分钟一次。重置时间按本地时区显示。右键可切换登录启动或退出。

## 更新和卸载

右键托盘图标，打开「自动检查更新」，可选 **每天**（默认）、**每周** 或 **永不**。选择「永不」后，仍可通过「检查更新」手动查询。

发现新版时，单击详情面板中的提示即可打开 GitHub 发布页。下载与安装由你决定。

双击新版安装包，选择「更新安装」即可。也可选「卸载并更新」，先卸载旧版再安装到原目录。覆盖安装遇到 Windows Installer 错误 1603 时，安装器会尝试后一种方式。

两种方式都会自动退出小组件，保留刷新间隔和登录启动设置，完成后默认重新运行。单独选「卸载」不会重启小组件，也不会删除 Codex 或登录信息。

## 数据与隐私

这是独立社区项目，与 OpenAI 无隶属关系。小组件通过本机 Codex 的 `account/rateLimits/read` 接口查询额度。Codex 使用已有登录状态联网，查询结束后关闭临时进程。小组件不直接读取登录令牌或聊天记录，不调用模型。检查更新时仅向 GitHub 请求公开版本信息，不发送账号或额度数据。刷新间隔、自动检查频率、上次检查时间和可用版本号保存在当前用户的注册表中。

若一直显示灰色横线，单击查看提示，并检查网络、Codex 登录状态和桌面版安装。反馈问题时请隐去账号信息和凭据。

## 从源码构建

在 Windows 上从仓库根目录运行以下 PowerShell 命令。脚本使用系统自带的 .NET Framework 编译器、MakeCab 和 Windows Installer，运行离线测试后在根目录生成 `CodexQuota-Setup-v<版本号>.exe`。再次构建只会覆盖同版本的安装包。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

[src](src) 包含小组件和安装器源码。[tests](tests) 里的 `test-update.ps1` 使用独立的测试产品验证安装和卸载，`test-refresh.ps1` 会通过本机 Codex 发起两次真实额度查询。两项都可在构建后按需运行。

Copyright © 2026 PatrickStarVv · [GPL-3.0-only](LICENSE)
