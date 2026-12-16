# ChatGPT Quota

在 Windows 任务栏查看 ChatGPT 账号的 Codex 剩余额度。有多个周期时，托盘显示最低剩余百分比。

[**下载 Windows 安装包 · v1.5.1**](https://github.com/PatrickStarVv/CodexQuota/releases/download/v1.5.1/ChatGPTQuota-Setup-v1.5.1.exe) · [更新日志](https://github.com/PatrickStarVv/CodexQuota/releases) · [反馈问题](https://github.com/PatrickStarVv/CodexQuota/issues)

## 使用

先登录 ChatGPT 桌面应用，再运行安装包。可勾选「开机自启」和「创建桌面快捷方式」。

| 操作 | 功能 |
| --- | --- |
| 悬停在数字上 | 查看剩余额度、重置倒计时和具体时刻 |
| 单击数字 | 打开详情面板，点「刷新」立即查询 |
| 右键数字 | 调整刷新间隔、检查更新、切换开机自启或退出 |

默认每 5 分钟刷新额度（`5m`），每天检查一次新版。发现新版时仅提示。

找不到数字时，点开任务栏右侧的 `∧`，把图标拖到时钟旁。

### 示例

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

- 右键打开「刷新间隔」，可选 1、2、5、10、15 或 30 分钟。
- 右键打开「检查更新」，可选「每天」「每周」「永不」。`Now` 立即检查，不改变计划。版本号在子菜单底部。
- 运行安装包，选择「更新」或「卸载」。更新保留设置，完成后默认重启小组件。同版本可选「重新安装」。

</details>

<details>
<summary>运行环境与显示说明</summary>

- 需要 Windows 和 .NET Framework 4.8。安装包未签名。
- 托盘数字和详情面板按剩余额度着色。50%～100% 为绿色，20%～49% 为琥珀色，0%～19% 为红色。
- 灰色横线表示暂时没有额度数据，可单击查看原因。
- 额度周期因账号而异，重置时刻按本地时区显示。悬停样式跟随 Windows。

</details>

<details>
<summary>资源占用与隐私</summary>

查询结束后会关闭临时进程。悬停显示上次查询结果，倒计时在本地计算。

设置保存在当前用户注册表中。小组件不直接读取登录令牌或聊天记录。检查更新只向 GitHub 请求公开版本信息。

</details>

<details>
<summary>从源码构建</summary>

在仓库根目录运行，离线测试通过后生成安装包。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

[安装测试](tests/test-update.ps1) 使用独立测试产品。[刷新测试](tests/test-refresh.ps1) 会发起两次真实额度查询。

</details>

独立社区项目，与 OpenAI 无隶属关系。© 2026 PatrickStarVv · [GPL-3.0-only](LICENSE)
