# 使用与开发

从 Releases 下载 Windows x64 安装程序。安装后启动 PCL.Mac.Win，在设置中选择 Java 和账号，在下载页面安装游戏。

## 开发

需要 Node.js 24、.NET 10 SDK 和 Windows x64。

```powershell
dotnet build PCL.Windows.sln -c Release
dotnet run --project PCL.Windows.Tests -c Release --no-build
dotnet publish PCL.Windows.Backend -c Release -r win-x64 --self-contained true -o artifacts/backend
cd electron
npm ci
npm test
npm start
```

运行 `npm run build` 生成 NSIS 安装包与更新元数据。Actions 在推送版本标签时发布安装包、blockmap 和 latest.yml。版本标签应与 `electron/package.json` 的版本一致。

## 架构

Electron 提供界面和自动更新。C# 后端复用游戏安装、启动、账号和资源管理核心，通过标准输入输出交换 JSON。账号令牌保存在 Windows DPAPI 保护的本地文件中。

## CurseForge

可设置 `PCLMAC_CURSE_FORGE_API_KEY`，或在 `PCL.Windows.Backend/Resources/Secrets.properties` 写入 `CURSE_FORGE_API_KEY=...`。Actions 使用仓库 Secret `CURSE_FORGE_API_KEY` 生成文件。打包后的密钥可被用户读取，请使用允许分发的密钥。

## 更新与限制

打包版本通过 GitHub Releases 检查并安装更新。旧 WPF 版本需要手动安装 Electron 版。EasyTier 房间码和回声洞尚未移植。Forge、NeoForge、账号登录和实际游戏启动仍需在 Windows 游戏环境验证。

许可与署名见 `licenses/`。
