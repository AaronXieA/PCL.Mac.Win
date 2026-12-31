# Plain Craft Launcher (PCL) Windows 社区移植版

本项目是第三方参考 PCL.Mac XE 和 PCL.Mac.Refactor 开发的 Windows Java 版启动器，采用 C#、.NET 10 和 WPF。原始 macOS 工程未被修改。

## 运行

Windows x64 可使用发布目录中的 `PCL.Windows.exe`。自包含版本可从 Releases 下载，或在本地发布到 `artifacts/win-x64-standalone/`，请保留同目录的全部文件。框架依赖版本需要安装 .NET 10 Windows Desktop Runtime。

1. 在「设置」中选择 Java，或获取并安装 Mojang Java 运行时。安装后保存设置。
2. 在「设置」中登录微软账号、配置受信任的第三方认证服务，或选择离线账号。
3. 在「下载」中刷新游戏版本，选择加载器并安装。Forge 和 NeoForge 需要先选择 Java，随后获取并选择加载器版本。
4. 在「启动」中选择实例并启动。游戏日志保存在本机应用数据目录的 `Logs` 下。

默认数据目录为 `%LOCALAPPDATA%\PCL-Community`。游戏根目录可在设置中修改。微软刷新令牌和第三方令牌使用 Windows DPAPI 保护，绑定当前 Windows 用户。第三方账号密码仅用于登录请求，不会保存。

## 已实现

- 版本清单、原版、Fabric、Forge 和 NeoForge 实例安装
- Windows 本地库提取、资源和日志配置下载、哈希校验、Java 运行时下载
- 微软设备码登录、离线账号、HTTPS Yggdrasil 账号和 Authlib Injector
- 微软账号皮肤上传、披风启用及隐藏
- Modrinth 和 CurseForge 搜索、兼容版本筛选、资源安装、停用及恢复
- 模组批量更新与备份撤回，CurseForge 功能需要 API 密钥
- Modrinth 与 CurseForge 整合包导入及导出，以及资源 ZIP 导出
- 服务器地址直连、任务取消、游戏日志

整合包导出会收集 mods、config、resourcepacks、shaderpacks、kubejs 和 defaultconfigs 中的文件。无法匹配远程项目的模组会进入覆盖文件。分享前请检查文件内容、个人信息和各资源的再分发许可。

## 开发和发布

安装 .NET 10 SDK。在项目目录运行以下命令。

```powershell
dotnet build PCL.Windows.sln
dotnet run --project PCL.Windows.Tests
dotnet run --project PCL.Windows.App
dotnet publish PCL.Windows.App -c Release -r win-x64 --self-contained true -o artifacts/win-x64-standalone
```

WPF 应用可在 Windows 上运行。其他平台可通过 `EnableWindowsTargeting` 交叉编译，无法在这些平台运行 WPF 界面。测试程序可跨平台运行。追加 `-- --online` 可测试 Mojang 版本及 Java 元数据接口。

```sh
dotnet run --project PCL.Windows.Tests -- --online
```

## 当前范围与验证

已在 macOS 上完成 .NET 解决方案构建、Windows x64 自包含交叉发布、离线测试和 Mojang 元数据在线测试。尚未在真实 Windows 上运行界面、安装 Forge/NeoForge、进入游戏或验证账号登录和皮肤操作。

原项目的 EasyTier 房间码联机、回声洞、应用内自动更新和部分工具箱功能尚未移植。目前联机支持服务器地址直连。Quilt 整合包暂不支持。CurseForge 作者禁用直接下载时，程序会提示手动获取文件。

## 署名与许可

这是第三方基于 PCL 独立开发的移植版本。请保留 `licenses/` 中的 PCL 许可及 PCL.Mac.Core 的 MIT 许可证和署名。

- PCL 原作者 [龙腾猫跃](https://afdian.com/a/LTCat) · [PCL 项目](https://github.com/Meloong-Git/PCL)
- [PCL.Mac XE](https://github.com/AaronXieA/PCL.Mac-XE)
- [Cylorine Studio / PCL.Mac.Refactor](https://github.com/CylorineStudio/PCL.Mac.Refactor)

Minecraft 和相关商标属于其各自权利人。本项目与 Mojang、Microsoft、Modrinth、CurseForge 无官方关联。

## CurseForge 密钥与更新

密钥加载顺序与 PCL.Mac XE 一致，优先读取环境变量 `PCLMAC_CURSE_FORGE_API_KEY`，其次读取程序目录下的 `Resources/Secrets.properties` 中的 `CURSE_FORGE_API_KEY`。Actions 可通过仓库 Secret `CURSE_FORGE_API_KEY` 生成该文件。发布包中的文件可被用户读取，请仅使用允许分发的密钥。

启动时检查本仓库最新 GitHub Release，也可在「更多」中手动检查。更新需要名为 `PCL.Windows-win-x64.zip` 的发布包及 GitHub 提供的 SHA-256 摘要。确认后下载、校验并重启更新。需要对程序目录具有写入权限。更新日志保存在本机应用数据目录的 Updates 下。
