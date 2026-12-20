# Android EGL Hook 与 ADOFAI Mod 目录接入记录

## 1. 任务目标

在 `StArray.ModManager` 中继续完成以下接入工作：

- 保留并接入 Android EGL Hook 与 AAR
- Mod 目录固定为 `ADOFAI/ModManager/mods`
- 检测到 `ADOFAI/enable_mod_manager` 后才启用管理器
- 启用标记文件包含 HTTP(S) 地址时，启动时自动下载并安装 Mod
- 记录操作步骤、修改内容和验证结果

## 2. 修改文件

- `src/StArray.ModManager.Android/Hosting/AdoFaiModManagerBootstrap.cs`
- `src/StArray.ModManager.Android/Hosting/AndroidHostServices.cs`
- `src/StArray.ModManager.Android/Hosting/AndroidModManagerBridge.cs`
- `src/StArray.ModManager.Android.Manager/ModManagement.cs`
- `src/StArray.ModManager.Android/Properties/AndroidManifest.xml`
- `docs/zh/ANDROID.md`

## 3. 详细操作步骤

### 3.1 检查已有 Android 接入

确认项目已经具备以下基础能力：

- `AndroidGraphicsHooks.CreateEgl(...)` 使用 `libEGL.so`
- `EglGraphicsHook` 已实现 `eglSwapBuffers`、`eglSwapBuffersWithDamageKHR`、Surface 生命周期和当前上下文追踪
- `StArray.ModManager.Android` 能生成 AAR 及 Android 程序集
- `samples/AndroidEglHook` 已提供 EGL 绘制、触摸转发和管理器窗口示例

因此本次没有重复实现 EGL 底层 Hook，也没有替换现有 AAR 结构。

### 3.2 添加 ADOFAI 启动引导

新建 `AdoFaiModManagerBootstrap.cs`，定义以下路径：

- `ADOFAI` 根目录位于 Android 外部存储根目录
- Mod 目录为 `ADOFAI/ModManager/mods`
- 启用标记为 `ADOFAI/enable_mod_manager`

`PrepareAsync()` 的行为如下：

1. 启用标记不存在时直接返回，不创建 Mod 管理器目录。
2. 启用标记存在时创建 `ADOFAI/ModManager/mods`。
3. 读取标记文件内容。
4. 内容为空或不是 HTTP(S) 地址时，只启用已有 Mod。
5. 内容是 HTTP(S) 地址时下载远程文件。
6. 下载限制为 128 MB，使用临时目录写入，避免把未完成文件暴露给 Mod 扫描器。
7. ZIP 文件限制为 4096 个条目和 128 MB 解压总大小。
8. 检查 ZIP 路径，拒绝目录穿越路径。
9. 将 ZIP 或 DLL 安装到独立的 Mod 子目录。
10. 下载结束后删除临时目录。

### 3.3 修改默认 Mod 路径

`AndroidHostServices.CreateBuilder(...)` 的默认 `.AddModDirectory(...)` 改为：

```text
ADOFAI/ModManager/mods
```

Mod 数据目录和 native 缓存仍保留在应用私有 `FilesDir` 和 `CacheDir` 下，避免改变现有运行时数据布局。

### 3.4 修改 Java 桥接启动行为

`AndroidModManagerBridge.Start(...)` 现在执行以下检查：

1. 没有 `ADOFAI/enable_mod_manager` 时返回 `Disabled`。
2. 有启用标记时运行 `PrepareAsync()`。
3. 使用 ADOFAI Mod 目录创建宿主。
4. 继续返回原有的宿主状态字符串。

调用方可以根据 `Disabled` 状态隐藏管理器界面或记录未启用原因。

### 3.5 修改管理器模块扫描路径

`src/Mobile/ModManagement.cs` 的 `DirectoryModSource` 改为扫描 ADOFAI Mod 目录。

`src/StArray.ModManager.Android.Manager/ModManagement.cs` 在初始化时先检查启用标记并执行下载准备。如果标记不存在，界面状态会显示：

```text
Mod Manager disabled: create ADOFAI/enable_mod_manager
```

### 3.6 添加 Android 权限声明

在 Android Manifest 中添加：

- `android.permission.INTERNET`
- API 32 及以下的 `READ_EXTERNAL_STORAGE`
- API 28 及以下的 `WRITE_EXTERNAL_STORAGE`

EGL Hook 所需的 native 库和 Hook 实现保持原有配置。

### 3.7 更新 Android 文档

在 `docs/zh/ANDROID.md` 中补充了：

- ADOFAI Mod 目录位置
- 启用标记文件行为
- URL 自动下载行为
- ZIP 和 DLL 安装规则
- 应用私有数据目录仍然用于 Mod 数据

## 4. 验证命令和结果

### Android 类库

执行：

```text
dotnet build src/StArray.ModManager.Android/StArray.ModManager.Android.csproj -c Release -r android-arm64 --no-restore
```

结果：成功，0 个警告，0 个错误。

### Android 管理器模块

执行：

```text
dotnet build src/StArray.ModManager.Android.Manager/StArray.ModManager.Android.Manager.csproj -c Release --no-restore
```

结果：成功，0 个警告，0 个错误。

### EGL Hook 示例

执行：

```text
dotnet build samples/AndroidEglHook -c Release --no-restore
```

随后使用用户提供的 Android SDK 目录重新执行构建，并定位到 NDK clang：

```text
Android SDK: D:/AndroidSDK
NDK: D:/AndroidSDK/ndk/27.2.12479018
Clang: D:/AndroidSDK/ndk/27.2.12479018/toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe
```

执行：

```text
dotnet build samples/AndroidEglHook -c Release --no-restore -p:AndroidSdkDirectory=D:/AndroidSDK -p:NdkClang=<clang.exe>
```

结果：C# 编译、EGL shim 编译和资源处理均已通过，最终 `BUILDAPPBUNDLE` 阶段因 Windows 页面文件不足导致 Java 进程无法申请 256 MB 虚拟内存，构建未生成完整 APK。输出同时提示 ImGui4NET 的 native 库暂不满足 Android 16 的 16 KB 页面大小要求。

可在页面文件或可用内存充足的构建环境中重试：

```text
dotnet build samples/AndroidEglHook -c Release -p:AndroidSdkDirectory=D:/AndroidSDK -p:NdkClang=<clang.exe>
```

## 5. 使用方式

在目标设备的 ADOFAI 外部目录下创建：

```text
ADOFAI/enable_mod_manager
```

空文件表示启用已有 Mod。

如果需要启动时下载一个包，将文件内容写成 HTTPS 地址，例如：

```text
https://example.invalid/mods/example.zip
```

下载包会安装到：

```text
ADOFAI/ModManager/mods/example/
```

## 6. 风险与注意事项

- Android 版本和目标游戏的存储策略可能影响对共享外部目录的访问。目标应用需要确保该目录可读写，或在宿主侧完成必要的存储授权。
- 当前 URL 下载机制按启用标记中的 URL 直接下载，未增加签名校验。正式发布时建议在包格式中加入哈希或签名校验。
- 启用标记中的 URL 每次进程启动都会尝试下载，并使用唯一目录避免覆盖已安装包。若需要版本更新策略，应增加版本清单或固定安装目录。
- EGL Hook 的底层实现和 AAR 组包流程沿用项目已有实现。真机仍需在 ARM64、目标 OpenGL ES 环境和匹配 NDK 下验证。
