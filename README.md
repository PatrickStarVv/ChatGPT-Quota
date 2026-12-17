# ChatGPT Quota

在 Windows 任务栏查看 ChatGPT 剩余额度

[**下载 Windows 安装包 · v1.5.1**](https://github.com/PatrickStarVv/CodexQuota/releases/download/v1.5.1/ChatGPTQuota-Setup-v1.5.1.exe) · [更新日志](https://github.com/PatrickStarVv/CodexQuota/releases) · [反馈问题](https://github.com/PatrickStarVv/CodexQuota/issues)

> **轻量、稳定、少打扰。**

## 使用

小组件通过本机已登录的 ChatGPT 桌面客户端查询周期额度。

| 托盘操作 | 功能 |
| --- | --- |
| 悬停 | 查看剩余额度、重置时间和倒计时 |
| 单击 | 打开详情面板，可手动刷新 |
| 右键单击 | 调整刷新间隔、检查更新、设置开机自启或退出小组件 |

默认每 5 分钟刷新额度，每天检查一次更新。发现新版本时只提示，不自动安装。

如果看不到托盘数字，点开任务栏右侧的 `∧`，将图标拖到时钟旁。

### 示例

额度周期因账号而异。同时有 5 小时和周额度时，托盘显示两者中较低的剩余百分比。

<table>
  <tr><th>PRO</th><th>PLUS</th></tr>
  <tr>
    <td valign="top"><img src="preview.png" width="395" alt="PRO 悬停和详情，周额度剩余 91%"></td>
    <td valign="top"><img src="preview-plus.png" width="395" alt="PLUS 悬停和详情，5 小时剩余 69%，周额度剩余 18%"></td>
  </tr>
</table>

## 其他说明

<details open>
<summary>刷新、更新与卸载</summary>

- **刷新间隔**　可选 1、2、5、10、15 或 30 分钟。面板上的 `5m` 表示每 5 分钟刷新一次。
- **检查更新**　可选「每天」「每周」或「永不」。点击 `Now` 可立即检查，不影响自动检查计划。子菜单底部显示当前版本。
- **更新与卸载**　运行安装包，选择「更新」或「卸载」。更新会保留设置，完成后默认重启小组件。同版本可选「重新安装」。

</details>

<details>
<summary>运行环境与显示说明</summary>

- 需要 Windows 和 .NET Framework 4.8。安装包未签名。
- 托盘数字和详情面板按剩余额度显示绿色（≥50%）、琥珀色（20%–49%）或红色（<20%）。
- 灰色横线表示暂时无法获取额度，单击可查看原因。
- 重置时间按本地时区显示。悬停提示使用 Windows 原生样式。

</details>

<details>
<summary>资源占用与隐私</summary>

- 倒计时在本地计算。悬停时显示上次查询结果，不发起新请求。
- 小组件不直接读取登录令牌或聊天记录。设置保存在当前用户的注册表中。
- 上一次查询结束前，不会发起重复查询。查询结束后关闭临时进程，失败后按设定的间隔重试。
- 检查更新时只向 GitHub 请求公开版本信息。

</details>

<details>
<summary>从源码构建</summary>

在仓库根目录运行，离线测试通过后生成安装包。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

[安装测试](tests/test-update.ps1) 使用独立测试产品。[刷新测试](tests/test-refresh.ps1) 会发起两次真实额度查询。

</details>

© 2026 PatrickStarVv · [GPL-3.0-only](LICENSE)
