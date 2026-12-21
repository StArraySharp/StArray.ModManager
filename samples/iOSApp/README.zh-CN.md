# iOS 真机宿主

[English](README.md)

示例在 `Documents/StArray.ModManager` 中保存 `disabled.json`、`interface.json` 和 `imgui.ini`。主窗口跟随安全区域和键盘调整大小，其他窗口的布局由 ImGui 保存。

启动页由 Dear ImGui 和 Metal 绘制。签名安装后，先为当前进程启用 JIT，再点 **Start after enabling JIT**。首次创建 `Documents/StArray.ModManager/mods` 时会复制 Hello Mod。管理面板与 Android 共享，支持开关、扫描、搜索、日志、界面偏好及 Mod 提供的设置。点搜索框调起系统键盘。

**Add Mod** 从系统文件选择器导入单个托管 DLL，不覆盖同名文件。多文件 Mod 请用“文件”复制到上述目录后点 **Scan**。只加载可信的 Mod。

需要 Python 3、.NET 11 SDK、Clang++、iPhoneOS SDK 和包含 imgui 子模块的 ImGui4NET 1.93.1 源码。在仓库根目录运行以下命令，输出路径必须尚不存在。

```bash
python samples/iOSApp/build_app.py \
  --coreclr /path/to/libcoreclr.dylib \
  --bcl /path/to/microsoft.netcore.app.runtime.ios-arm64.11.0.1.nupkg \
  --clrjit /path/to/libclrjit.dylib \
  --imgui4net ../ImGui4NET \
  --sdk /path/to/iPhoneOS.sdk \
  --output artifacts/ios/ModManager-ImGui.app --ipa
```

产物未签名。请签名 Frameworks 内各动态库和应用。若分开编译，可用 `--executable <main.mm 编译产物> --imgui-dylib <libimgui.dylib>` 替代 `--sdk`。动态库须包含 Metal 后端及 ImGui4NET 的 LP64 别名。使用 xtool SDK 27.1 与 LLD 22 时，运行 `prepare_link_sdk.py <SDK> <新目录>` 为链接器生成兼容的桩文件，编译仍使用原 SDK。

## Seam 自检

启动后进入 **Console → Settings → Test native hook**。成功时状态和日志会显示 `12 -> 36 -> 12`。自检在独立匿名页上执行，验证原生回调、调用原函数、禁用和释放。它不能证明签名 dylib、托管 JIT 代码页或 arm64e 入口可修改。

示例通过 Mod 的 `context.Services` 提供 `INativeHookFactory` 和进程级 `SeamCooperativeCoordinator`。仅对宿主能完全协调的目标使用。安装和恢复期间整页暂时不可执行，所有可能进入同页代码或跳板的调用均须用同一协调器的 `EnterExecution()` 包裹。有独立原生线程的应用须替换协调器。托管 Hook 还需关闭分层编译，示例已在启动 CoreCLR 前设置。iOS 即使开启 JIT 也可能拒绝修改代码页。
