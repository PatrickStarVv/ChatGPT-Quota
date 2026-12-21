# ChatGPT Quota

在 Windows 任务栏查看 ChatGPT 剩余额度

[**下载 Windows 安装包**](https://github.com/PatrickStarVv/ChatGPT-Quota/releases/latest) · [更新日志](https://github.com/PatrickStarVv/ChatGPT-Quota/releases) · [反馈问题](https://github.com/PatrickStarVv/ChatGPT-Quota/issues)

> **轻量、稳定、少打扰。**

## 使用

需要 Windows 和 .NET Framework 4.8。小组件通过本机已登录的 ChatGPT 桌面客户端查询额度。

| 托盘操作 | 功能 |
| --- | --- |
| 悬停 | 查看剩余额度、倒计时和重置时刻 |
| 单击 | 查看详情、手动刷新，有新版时可选择下载或忽略 |
| 右键 | 切换额度周期、设置刷新间隔、检查更新、开机自启或退出 |

同时有两项额度时，托盘默认显示「5小时」。右键选择「额度周期」可切换到「周额度」，重启后保留选择。悬停或单击可查看两项额度。只有一项时，菜单会隐藏「额度周期」。

如果看不到托盘数字，点开任务栏右侧的 `∧`，将图标拖到时钟旁。

### 示例

<table>
  <tr><th>Pro 200</th><th>Plus（已选周额度）</th></tr>
  <tr>
    <td valign="top"><img src="preview.png" width="395" alt="Pro 200 悬停和详情，周额度 91%   5d 0h (周六 12:28)"></td>
    <td valign="top"><img src="preview-plus.png" width="395" alt="Plus 悬停和详情，5小时 69%   2h 39m (周一 14:44)，周额度 18%   3d 4h (周四 16:15)"></td>
  </tr>
</table>

## 刷新、更新与卸载

- **刷新间隔**　默认每 5 分钟刷新，可选 1、2、5、10、15 或 30 分钟。面板上的 `5m` 表示每 5 分钟刷新一次。
- **检查更新**　右键选择「检查更新」，可设为「每天」（默认）、「每周」或「永不」。菜单底部显示当前版本。自动检查失败时，30 分钟后静默补查一次。
- **新版提醒**　托盘数字右上角的红点表示有新版。单击数字，选择「忽略此版本」即可隐藏红点。下一版仍会提醒。右键选择「检查更新 → Now」可手动查看已忽略的版本。
- **下载**　点击「前往下载」打开 [GitHub 最新版发布页](https://github.com/PatrickStarVv/ChatGPT-Quota/releases/latest)，查看更新日志并下载 `.exe` 安装包。运行安装包，点击「更新」即可保留原有设置。
- **卸载**　双击安装目录中的 `Uninstall`，也可在 Windows「设置 → 应用 → 已安装的应用」或原安装包中选择「卸载」。如需保留偏好，取消勾选「同时删除小组件设置」。卸载不影响 ChatGPT 登录状态。

<details>
<summary>显示与隐私</summary>

- 绿色表示剩余至少 50%，琥珀色表示剩余 20%–49%，红色表示不足 20%。灰色横线表示暂时无法获取额度。
- 短暂断网时，灰色数字显示上次额度，悬停可查看上次成功刷新时间。最多保留一个刷新间隔，再次失败或额度重置后改为横线。
- 倒计时在本地计算，悬停不发起查询。上一次查询结束前不会重复刷新。
- 设置保存在当前用户的注册表中。小组件不直接读取登录令牌或聊天记录。
- 检查更新只读取 GitHub 公开发布信息，不自动下载或运行安装包。

</details>

<details>
<summary>本地构建与发布</summary>

在 Windows 项目根目录运行，默认执行离线测试并在根目录生成带版本号的安装包。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

维护者先登录 GitHub CLI，在 `main` 提交版本改动和 [本次发布说明](RELEASE.md)。以下命令会重新构建、运行隔离安装测试、推送提交、创建 GitHub Release 并核对安装包哈希。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Publish
```

[刷新测试](tests/test-refresh.ps1) 可单独运行，会发起两次真实额度查询。

</details>

© 2026 PatrickStarVv · [GPL-3.0-only](LICENSE)
