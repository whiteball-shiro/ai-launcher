# AI 启动器

AI 启动器是一个 Windows 桌面工具，用于集中管理你在本机安装的 AI 客户端。每个客户端仍在自己的窗口中运行。请先自行安装所需客户端，便携包只提供启动器。

## 使用方法

在带有 .NET Framework 4.7.2 或兼容的更新版 .NET Framework 4.x 的 Windows 10 或 Windows 11 上，解压便携包并双击 `AILauncher.exe`。

- 首次运行会显示 ChatGPT、DeepSeek Harness、Kimi、Gemini 和 Antigravity 的预设入口。找不到入口时，可用「重新绑定入口」选择本机实际安装的应用。
- 在「添加应用」中重新扫描 Windows 应用和开始菜单快捷方式，或浏览选择本机的 `.exe` 或 `.lnk` 文件。启动器会尝试从本机入口提取图标。
- 选择应用后点击「启动应用」。按钮显示「正在运行 · 点击退出」时，点击会直接终止对应进程。请先在客户端内保存工作。
- 在「设置」中可选择点击关闭按钮时最小化到系统托盘或直接关闭程序。通过托盘图标可再次打开窗口，也可以从托盘菜单退出启动器。
- 启动器把配置保存在 `%LocalAppData%\AILauncher\config.json`。解压到其他目录仍会使用当前 Windows 用户的同一份配置。

可在仓库的 [Releases](../../releases) 下载便携 ZIP 和 `SHA256SUMS.txt`。用 PowerShell 计算下载文件的 SHA-256，并与校验文件中同名文件的值对照。

```powershell
Get-FileHash .\AILauncher-v0.1.0-windows.zip -Algorithm SHA256
```

## 从源码构建

安装 Visual Studio 或 Visual Studio Build Tools，选择「.NET 桌面开发」或「.NET 桌面生成工具」，并安装 .NET Framework 4.7.2 targeting pack。打开 Visual Studio Developer PowerShell，进入源码目录后执行以下命令。

```powershell
msbuild.exe .\AILauncher.csproj /t:Rebuild /p:Configuration=Release /nologo /v:minimal
```

输出文件为 `bin\Release\AILauncher.exe`。

## 许可证

本项目采用 MIT 许可证，详见 [LICENSE](LICENSE)。
