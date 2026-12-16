# ChatGPT Quota

在 Windows 任务栏查看 ChatGPT 剩余额度。悬停看重置倒计时，单击看详情。

[**下载 Windows 安装包 · v1.5.0**](https://github.com/PatrickStarVv/CodexQuota/releases/download/v1.5.0/ChatGPTQuota-Setup-v1.5.0.exe) · [更新日志](https://github.com/PatrickStarVv/CodexQuota/releases) · [反馈问题](https://github.com/PatrickStarVv/CodexQuota/issues)

## 使用

先登录新版 ChatGPT 桌面应用，再运行安装包。需要桌面图标时，勾选「创建桌面快捷方式」。

托盘显示剩余百分比，多个周期取最低值。悬停提示的字号和样式跟随 Windows。

### 示例

<table>
  <tr><th>PRO · 周额度</th><th>PLUS · 5 小时和周额度</th></tr>
  <tr>
    <td valign="top"><img src="preview.png" width="395" alt="PRO 悬停提示和详情面板，周额度剩余 91%，距周六 12:28 重置还有 5d 0h"></td>
    <td valign="top"><img src="preview-plus.png" width="395" alt="PLUS 悬停提示和详情面板，5 小时额度剩余 69%，周额度剩余 18%，托盘显示 18"></td>
  </tr>
</table>

- **找不到数字** 时，点开任务栏右侧的 `∧`，把图标拖到时钟旁。
- **单击数字** 可查看详情、手动刷新。时钟旁的 `5m` 表示每 5 分钟刷新一次。
- **右键数字** 可调整「刷新间隔」（默认 5 分钟）、切换「开机自启」、检查更新或退出小组件。
- **检查更新** 默认每天一次，也可选「每周」或「永不」。选 **Now** 立即检查，菜单底部显示当前版本。
- **双击安装包** 可更新或卸载。更新会保留设置，完成后默认重启小组件。

## 其他说明

<details>
<summary>运行环境与常见问题</summary>

- 需要 Windows 和 .NET Framework 4.8，在 Windows 11 x64 上测试。安装包未签名。
- 额度降至 25% 时数字变为琥珀色，降至 10% 时变红。重置时间按本地时区显示。
- 若一直显示灰色横线，单击查看提示，并检查网络和 ChatGPT 登录状态。
- 发现新版时，单击面板中的版本提示可打开 GitHub 发布页。小组件不会自动下载安装包。

</details>

<details>
<summary>数据与隐私</summary>

小组件沿用 ChatGPT 桌面应用的登录状态，通过内置 Codex 组件的 `account/rateLimits/read` 读取套餐额度。查询后关闭临时进程，不调用模型，不直接读取登录令牌或聊天记录。

设置和版本检查记录保存在当前用户的注册表中。检查更新只向 GitHub 请求公开版本信息，不发送账号或额度数据。

</details>

<details>
<summary>从源码构建</summary>

在 Windows 上打开仓库根目录，运行以下命令。离线测试通过后，安装包会生成在根目录。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

[源码](src) · [测试](tests) · `test-update.ps1` 使用独立测试产品，`test-refresh.ps1` 会发起两次真实额度查询。

</details>

独立社区项目，与 OpenAI 无隶属关系。© 2026 PatrickStarVv · [GPL-3.0-only](LICENSE)
