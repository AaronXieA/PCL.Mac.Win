# PCL.Mac.Win

PCL.Mac XE 的 Windows 社区移植版，使用 C#、.NET 10 和 WPF。

## 功能

- 原版、Fabric、Forge、NeoForge 安装与启动
- 微软、离线和第三方账号
- Modrinth、CurseForge 资源管理与整合包导入导出
- Java 运行时管理、模组更新与备份

## 下载

在 [Releases](https://github.com/AaronXieA/PCL.Mac.Win/releases) 下载 Windows x64 压缩包，解压后运行 `PCL.Windows.exe`。

## 构建

需要 .NET 10 SDK。在 Windows 上运行

```powershell
dotnet build PCL.Windows.sln
dotnet run --project PCL.Windows.App
```

详细说明和当前限制见 [使用指南](docs/guide.md)。

## 署名

第三方基于 [PCL](https://github.com/Meloong-Git/PCL) 和 [PCL.Mac XE](https://github.com/AaronXieA/PCL.Mac-XE) 独立开发。感谢 [龙腾猫跃](https://afdian.com/a/LTCat) 与 Cylorine Studio。许可见 `licenses/`。
