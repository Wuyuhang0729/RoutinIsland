# Routin Island · 额度悬浮岛

把 Routin 的**本周剩余额度**放在 Windows 屏幕顶端。平时只显示图标、剩余金额、百分比和进度条。鼠标移上去就能查看当前套餐、周月用量和下次重置时间。展开和收起时，底边始终保持水平，两侧圆角平滑过渡。

<p align="center">
  <img src="悬浮岛动效预览.gif" width="530" alt="悬浮岛从屏幕顶部向下展开，轻微回弹后显示周、月额度，再收回周剩余小条">
</p>

<p align="center">
  <a href="https://github.com/Wuyuhang0729/RoutinIsland/releases/latest/download/RoutinIsland.exe"><strong>下载 Windows x64 正式版</strong></a> ·
  <a href="https://github.com/Wuyuhang0729/RoutinIsland/releases/latest">发行说明与校验文件</a> ·
  <a href="使用说明.md">完整使用说明</a> ·
  <a href="https://routin.ai/dashboard/plans">Routin 套餐页</a>
</p>

## 第一次使用

1. 下载并双击 `RoutinIsland.exe`。需要 Windows x64 和 .NET Framework 4.7.1 或更高版本。
2. 在 [Routin 套餐页](https://routin.ai/dashboard/plans) 查看现有的套餐 API Key，复制以 `plan-` 开头的订阅密钥。无需重置密钥。
3. 在悬浮岛中粘贴密钥，点击 **连接并查看**。如果只想临时连接，取消勾选「使用当前 Windows 账户加密保存」。

## 拖到顶部，松手吸附

按住标题栏拖到当前屏幕上沿，松手后悬浮岛会自动居中。向下拖即可恢复自由悬浮。也可以右键选择「吸附到屏幕顶部」。

<p align="center">
  <img src="docs/snap.gif" width="530" alt="拖动自由悬浮的小条到屏幕上沿，松手后吸附到顶部中央">
</p>

贴顶后，悬停约 0.18 秒展开，移开约 0.42 秒收起。收起途中移回鼠标，悬浮岛会从当前位置重新展开。右键选「保持展开」可以固定详情。

## 一眼看懂周剩余

<p align="center">
  <img src="docs/weekly.gif" width="530" alt="模拟周剩余从 100% 降到 0%，进度条在 20% 和 10% 时变色">
</p>

进度条表示**剩余比例**。例如每周有 50 美元额度，已用 8.60 美元时，悬浮岛显示剩余 **$41.40 · 83%**。剩余降到 20% 时变为金色，降到 10% 时变为珊瑚色。以上动图均使用离线示例数据，额度变化做了加速演示。

展开后可以分别查看周、月已用金额和剩余额度。同一笔消费会计入两个周期，用量无需相加。重置时间按 Windows 本地时区显示。没有月上限时显示「不限」，没有周额度的 Token 资源包显示剩余 Token。

## 同步与隐私

| 操作 | 效果 |
| --- | --- |
| 按 F5 或点刷新按钮 | 立即查询当前套餐，平时约每分钟自动同步 |
| 隐藏到托盘 | 保持同步，单击托盘图标可唤回窗口 |
| 更换密钥 | 切换到另一个订阅 |
| 断开并清除本机密钥 | 移除本机保存的密钥，Routin 账户不受影响 |
| 退出 | 停止查询并关闭程序 |

这是一个非官方桌面工具。程序通过 HTTPS 直接请求 `GET https://api.routin.ai/plan/v1/usage`，不读取浏览器 Cookie，也不保存用量历史。网络错误时请查看上次更新时间，遇到限流后程序约 5 分钟再试。

选择保存时，程序通过 Windows DPAPI 使用当前用户身份加密密钥，保存在 `%LOCALAPPDATA%\RoutinIsland\subscription.dat`。请勿在截图、Issue 或代码中分享密钥。

## 从源码构建

安装 Visual Studio 2022 的 .NET 桌面开发工具和 .NET Framework 4.7.1 Targeting Pack，在项目目录中打开 PowerShell。

```powershell
# 离线验证额度计算、接口错误处理、吸附和弹簧动画
.\build.ps1 -Offline

# 构建程序。如当前程序正在运行，先从托盘退出
.\build.ps1
```

运行中的版本也可以保留，使用 `.\build.ps1 -Stage` 即可生成独立的 `RoutinIsland.next.exe`。界面与动画位于 [Island.xaml](src/Island.xaml) 和 [Island.cs](src/Island.cs)，用量查询与本机存储位于 [Usage.cs](src/Usage.cs)。
