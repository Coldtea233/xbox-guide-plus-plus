# Xbox Guide++

给没有 Xbox Guide 键的手柄加一个快捷入口；用自定义的手柄或键盘组合键打开 Steam 大屏幕菜单，也可以发送 Xbox Guide 键
<img width="1236" height="962" alt="image" src="https://github.com/user-attachments/assets/a0ccd202-8b2c-4431-9af8-d9c688e26f3b" />

## 构建

在 Windows x64 上安装 .NET 8 SDK，然后从仓库根目录运行：

```powershell
dotnet publish SteamGuide/SteamGuide.csproj -c Release -o artifacts/XboxGuidePortable
```

仓库源码始于 1.2.0 的快照，目前包含 1.3.0 的更新。较早版本的 Release 附有原版便携 ZIP；GitHub 自动生成的源码归档不代表对应旧版的源码

Xbox Guide++ 是独立工具，与微软、Xbox 和 Valve 无隶属关系。Microsoft Fluent System Icons 的许可见 `SteamGuide/ThirdPartyNotices.txt`。
