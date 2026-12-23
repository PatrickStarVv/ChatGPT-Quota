# ChatGPT Quota

在 Windows 任务栏查看 ChatGPT 剩余额度。

> **轻量 · 稳定 · 安全 · 可控**

[**下载 Windows 安装包**](https://github.com/PatrickStarVv/ChatGPT-Quota/releases/latest) · [更新日志](https://github.com/PatrickStarVv/ChatGPT-Quota/releases) · [反馈问题](https://github.com/PatrickStarVv/ChatGPT-Quota/issues)

<p align="center"><img src="assets/tray-guide.png" width="617" alt="找不到额度数字？点击任务栏右侧的 ∧，按住额度数字，拖到下方任务栏松开。"></p>

- **悬停**　查看剩余额度和重置时间
- **单击**　查看详情、手动刷新
- **右键**　切换额度周期、调整刷新间隔、检查更新或查看版本号

<table align="center">
  <tr><th>Pro 200 · 周额度</th><th>Plus · 5小时（默认）</th></tr>
  <tr>
    <td align="center" valign="top" width="332"><img src="assets/preview-pro.png" width="256" alt="Pro 200，周额度 91%"></td>
    <td align="center" valign="top" width="332"><img src="assets/preview-plus.png" width="256" alt="Plus 默认显示 5小时额度 69%，周额度剩余 18%"></td>
  </tr>
</table>

## 使用说明

需要 Windows、.NET Framework 4.8 和已登录的 ChatGPT 桌面应用。

- **额度周期**　有两项额度时，默认显示「5小时」，右键可切换至「周额度」。
- **刷新间隔**　可选 1、2、5、10 分钟，默认 5 分钟。
- **更新提醒**　首次启动时检查更新，之后每 24 小时自动检查一次。看到红点，单击数字即可前往 GitHub 下载或忽略此版本。
- **安装与更新**　直接运行最新版安装包，结果在原窗口显示，失败时可重试。
- **卸载方式**　双击安装目录中的 `Uninstall`，或在 Windows「已安装的应用」中卸载。

<details>
<summary>显示与隐私</summary>

- 绿色表示剩余至少 50%，琥珀色表示 20%–49%，红色表示不足 20%。
- 数字颜色随任务栏背景明暗自动调整，支持透明任务栏。每次取色仅读取图标附近的 9 个像素，不保存或上传图像。
- 灰色数字表示上次额度，最多保留一个刷新间隔。横线表示暂无数据。
- 设置保存在本机。小组件不直接读取登录令牌或聊天记录，不自动下载安装包。

</details>

<details>
<summary>本地构建与发布</summary>

在 Windows 项目根目录运行 `.\build.ps1`，执行离线测试并生成安装包。

正式发布前，登录 GitHub CLI，在 `main` 分支提交改动。发布时直接传入更新日志，脚本会测试、打包、推送并校验安装包。

```powershell
.\build.ps1 -Publish -Notes "本次更新内容"
```

</details>

© 2026 PatrickStarVv · [GPL-3.0-only](LICENSE)
