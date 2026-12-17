# ChatGPT Quota

在 Windows 任务栏查看 ChatGPT 剩余额度

[**下载 Windows 安装包 · v1.6.0**](https://github.com/PatrickStarVv/ChatGPT-Quota/releases/download/v1.6.0/ChatGPT-Quota-Setup-v1.6.0.exe) · [更新日志](https://github.com/PatrickStarVv/ChatGPT-Quota/releases) · [反馈问题](https://github.com/PatrickStarVv/ChatGPT-Quota/issues)

> **轻量、稳定、少打扰。**

## 使用

小组件通过本机已登录的 ChatGPT 桌面客户端查询周期额度。

| 托盘操作 | 功能 |
| --- | --- |
| 悬停 | 查看剩余额度、倒计时和重置时刻 |
| 单击 | 打开详情面板，可手动刷新 |
| 右键单击 | 调整刷新间隔、检查更新、设置开机自启或退出小组件 |

默认每 5 分钟刷新额度，每天检查一次更新。发现新版时只提示，点击「立即更新」才会下载。

如果看不到托盘数字，点开任务栏右侧的 `∧`，将图标拖到时钟旁。

### 示例

额度周期因账号而异。同时有 5 小时和周额度时，托盘显示两者中较低的剩余百分比。

<table>
  <tr><th>Pro 200</th><th>Plus</th></tr>
  <tr>
    <td valign="top"><img src="preview.png" width="395" alt="Pro 200 悬停和详情，周额度 91%   5d 0h (周六 12:28)"></td>
    <td valign="top"><img src="preview-plus.png" width="395" alt="Plus 悬停和详情，5小时 69%   2h 39m (周一 14:44)，周额度 18%   3d 4h (周四 16:15)"></td>
  </tr>
</table>

## 其他说明

<details open>
<summary>刷新、更新与卸载</summary>

- **刷新间隔**　可选 1、2、5、10、15 或 30 分钟。面板上的 `5m` 表示每 5 分钟刷新一次。
- **检查更新**　可选「每天」「每周」或「永不」。点击 `Now` 可立即检查，不影响自动检查计划。子菜单底部显示当前版本。
- **应用内更新**　从 v1.6.0 起，点击「立即更新」下载，验证通过后在安装窗口确认。下载可以取消，更新保留设置并默认重启小组件。
- **旧版升级**　从 v1.6.0 之前的版本升级，请手动运行安装包，选择「更新」。安装程序会自动卸载旧版，默认在原位置旁新建 `ChatGPT-Quota` 文件夹，也可另选目录。刷新间隔和检查更新频率会保留，自启和桌面快捷方式沿用原选择。快捷方式更名为 `ChatGPT Quota`。
- **卸载**　运行安装包，选择「卸载」。默认勾选「同时删除小组件设置」，取消勾选可保留刷新间隔和检查更新频率。升级和卸载均不影响 ChatGPT 登录状态。

</details>

<details>
<summary>运行环境与显示说明</summary>

- 需要 Windows 和 .NET Framework 4.8。应用内更新会验证独立签名。安装包未做 Windows 代码签名，系统仍可能提示风险。
- 托盘数字和详情面板按剩余额度显示绿色（≥50%）、琥珀色（20%–49%）或红色（<20%）。
- 灰色横线表示暂时无法获取额度，单击可查看原因。
- 悬停提示使用 Windows 原生样式。括号内按本地时间显示额度何时重置，例如 `周六 12:28`。

</details>

<details>
<summary>资源占用与隐私</summary>

- 倒计时在本地计算。悬停时显示上次查询结果，不发起新请求。
- 小组件不直接读取登录令牌或聊天记录。设置保存在当前用户的注册表中。
- 上一次查询结束前，不会发起重复查询。查询结束后关闭临时进程，失败后按设定的间隔重试。
- 检查更新时只向 GitHub 请求公开版本信息。更新包验证失败时不会运行安装程序。

</details>

<details>
<summary>从源码构建</summary>

在仓库根目录运行，离线测试通过后在 `src/build` 生成本地安装包。本地构建未内置发布公钥，更新入口会打开 GitHub 发布页。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

[安装测试](tests/test-update.ps1) 使用独立测试产品。[刷新测试](tests/test-refresh.ps1) 会发起两次真实额度查询。

在 [GitHub Actions](.github/workflows/release.yml) 中手动运行 `Windows release`，选择 `main`，填写版本号（如 `v1.6.0`）。默认只构建和验签。正式发布时勾选 `publish`，工作流会为通过验证的提交创建版本标签，再上传安装包。

仓库变量 `UPDATE_PUBLIC_KEY` 存放 RSA-3072 公钥模数，`release` 环境的 `UPDATE_PRIVATE_KEY` 存放 PKCS#8 私钥，均用 Base64 编码。仅允许 `main` 使用该环境。工作流会核对公钥指纹，私钥仅用于签名步骤，切勿提交到仓库。

发布说明末尾的隐藏注释包含更新签名，修改日志时请保留。

</details>

© 2026 PatrickStarVv · [GPL-3.0-only](LICENSE)
