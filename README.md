# StArray.ModManager

通用、可嵌入的 Mod 管理器，支持 CLI、Windows、Linux、Android 及 Unity Mono/IL2CPP 接入。

[简体中文文档](docs/zh/README.md) · [English documentation](docs/en/README.md) · [1.x 迁移指南](docs/zh/MIGRATION.md) · [iOS 实验示例](samples/iOSApp/README.zh-CN.md)

安装 .NET SDK 11.0.100 和 .NET 10 运行时，并准备 [Seam 源码](docs/zh/SEAM.md)，即可从仓库根目录运行无界面示例：

```bash
dotnet run --project samples/HeadlessHost -c Release -- --once
```

完整构建、测试和各平台接入方式见文档。[中文示例索引](samples/INTEGRATIONS.zh-CN.md) · [English sample index](samples/INTEGRATIONS.md)

## 许可证

本项目以 [GNU 宽通用公共许可证第 3 版（LGPL-3.0-only）](LICENSE) 授权，SPDX 标识为 `LGPL-3.0-only`。

LGPLv3 以 [GNU 通用公共许可证第 3 版（GPL-3.0-only）](COPYING) 的条款为基础，并附加 LGPLv3 的额外许可。分发本项目或其衍生作品时，请遵守相应条款，并随附 [LGPLv3](LICENSE) 与 [GPLv3](COPYING) 全文。第三方依赖仍适用其各自的许可证。
