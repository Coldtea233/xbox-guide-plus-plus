# Xbox Guide++

给没有 Xbox Guide 键的手柄加一个快捷入口。用自定义的手柄或键盘组合键打开 Steam 大屏幕菜单，也可以发送 Xbox Guide 键。

下载便携版请打开仓库的 **Releases** 页面，选择所需版本的 `win-x64.zip`，完整解压后运行 `Xbox Guide++.exe`。便携包自带运行时，适用于 Windows 10（2004 及以上）和 Windows 11 的 x64 系统。

- 点击「手柄组合键」录制同一只手柄上的至少两个键。键盘默认组合键为 `Ctrl + Alt + F11`，可在「键盘组合键」中修改。
- 在 Steam 大屏幕按组合键即可打开菜单。关闭软件窗口后，监听仍在系统托盘运行，可从托盘暂停或退出。
- 勾选「长按 1 秒触发」后，键盘和手柄都需要持续按住整个组合键。短按仍由前台应用正常处理。
- 默认发送 Steam 快捷键。在游戏中使用时需要启用 Steam 覆盖界面。若要模拟 Xbox Guide 键，可在「发送方式」中切换，系统需已安装 ViGEmBus。

## 从源码构建

在 Windows x64 上安装 .NET 8 SDK，然后从仓库根目录运行：

```powershell
dotnet publish SteamGuide/SteamGuide.csproj -c Release -o artifacts/XboxGuidePortable
```

仓库源码始于 1.2.0 的快照。较早版本的 Release 附有原版便携 ZIP；GitHub 自动生成的源码归档不代表对应旧版的源码。

Xbox Guide++ 是独立工具，与微软、Xbox 和 Valve 无隶属关系。Microsoft Fluent System Icons 的许可见 `SteamGuide/ThirdPartyNotices.txt`。
