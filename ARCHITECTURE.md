**Remake 架构规划（讨论稿）**

> 实施已开始。本文保留完整目标和迁移原则；当前已经落地的 API、构建方法与验证范围以 [文档](docs/zh/README.md) 和 [图形接入说明](docs/zh/GRAPHICS.md) 为准。下文的“尚未实现”和 API 草案描述其规划阶段状态，不能用作当前实现清单。

项目名统一使用 `StArray.ModManager` 前缀。本文规划八个模块的职责与依赖，尚未确定具体接口签名和配置格式。

目标是接入多种 App 的通用 Mod 管理器，包括原生 C/C++ 程序、普通 C#/.NET 程序、Unity Mono 与 Unity IL2CPP 程序。

当前先约定目标 App 的实现语言可以不同，首版 Mod 以托管 .NET 程序集为主。原生插件等其他 Mod 格式通过加载器扩展，不把“支持 C++ App”等同于“已支持 C++ Mod”。

已确定的补充约束：Android 使用 .NET for Android 构建，但最终 AAR 面向原生 Android 宿主，需包含 Java API/bootstrap、托管程序集、所选 Mono 或 CoreCLR runtime 及必要 ABI 原生库；AAR 不仅是 Manifest 壳。CoreCLR 与 Mono 作为运行时变体分别评估，不能假定两套 runtime 可在一个包中混用。跨平台托管 Hook 使用 `Remake/external/Seam` 子模块，旧原生 Hook 源码保留为迁移参考。重制尽量兼容现有 Mod API，同时允许必要的 API 更改，须记录理由、影响范围与迁移方式。源码兼容与旧 DLL 二进制兼容分别验证，具体约定见第 18 节；ImGui 启用与显示条件见第 19 节。

最终图形选型：使用 **ImGui4net + OpenTK**；Android 优先复用 ImGui4net 自带的 Android 后端。保留并完善现有原生库解析器的多回调分发机制，支持同一托管程序集的多个原生库搜索回调，见第 21 节。具体依赖版本和后端调用签名在实施时核对并固定。

**1. 三个相互独立的维度**

| 维度 | 决定什么 | 所属模块 |
| --- | --- | --- |
| 操作系统与架构 | 进程接入、系统 API、原生模块装载、内存保护、Hook、输入和图形接入 | Android / Windows / Linux / iOS |
| 目标 App 的运行时和引擎 | 是否有托管元数据、对象访问、Unity 生命周期或引擎 UI | 可选 Backend；Unity 是其中一种 |
| Mod 格式与管理规则 | 元数据、依赖、安装、加载、卸载、配置与资源所有权 | 主项目 |

主项目应能在没有 Unity、没有反射元数据、没有窗口和没有渲染循环的目标中运行。平台服务已足够满足原生 Hook 类 Mod 时，不要求创建额外的引擎后端。

**2. 源码目录**

```text
Remake/
  ARCHITECTURE.md
  src/
    StArray.ModManager/
    StArray.ModManager.Analyzer/
    StArray.ModManager.Backend.Common/
    StArray.ModManager.Backend.Unity/
    StArray.ModManager.Android/
    StArray.ModManager.Windows/
    StArray.ModManager.Linux/
    StArray.ModManager.iOS/
```

后续测试、示例、开发宿主和打包脚本分别放到 `Remake/tests`、`Remake/samples`、`Remake/tools`、`Remake/build`。本机游戏目录与部署路径使用被忽略的本地配置，不写入正式项目构建步骤。

以下各模块的内部目录是规划建议；实际源码、样例和已实现能力以 README 及对应平台文档为准。

**3. StArray.ModManager：管理器产品与 Mod API**

职责：

- 提供 Mod 开发入口，例如 `IModPlugin`、`IModContext`、Mod 元数据与生命周期契约。
- 提供可扩展的 Mod 格式加载机制，首版实现 .NET 程序集加载器。
- 发现与校验 Mod、解析依赖与版本约束、检查缺失依赖和循环依赖。
- 管理加载、启用、禁用、卸载、失败清理及重新加载的状态转换。
- 为每个 Mod 建立资源作用域，登记 Hook、订阅、定时任务和可释放资源。
- 管理 .NET Mod 的 AssemblyLoadContext、明确的契约程序集共享清单和私有依赖解析。
- 管理配置、Mod 设置、日志、安装更新和待重启替换队列。
- 提供管理器应用状态及可选管理界面；界面读取状态并调用服务。
- 提供接受平台服务与可选后端的 Host 启动入口，不自行猜测当前 OS 或引擎。

建议内部目录：

```text
Api/              对 Mod 作者公开的稳定接口
Hosting/          启动、服务装配参数、运行状态与停止流程
Mods/             发现、依赖、状态机、格式加载器
Loading/          .NET ALC、共享契约与依赖解析
Lifetimes/        每 Mod 的资源作用域与回调跟踪
Configuration/    管理器配置与 Mod 设置存储
Packages/         安装、更新、校验与替换队列
Diagnostics/      日志与诊断记录
UI/               应用状态、管理器页面与可选 ImGui 前端
```

边界：

- ModLoader 不调用 UI 的静态方法；设置恢复由配置服务完成。
- 新通用 Mod 契约的基础生命周期不使用 `ImDrawListPtr` 等渲染器类型；UI 扩展单独提供可选接口。旧 `Runtime.IModPlugin` 的 ImGui 回调可通过兼容面转接，或按有说明的 API 迁移方案调整，不为旧签名强制耦合基础 SDK 与 ImGui。
- 关闭或隐藏管理界面不停止 Mod 的业务生命周期。
- 不强制每个 Mod 拥有 `Update`、Unity 主线程或渲染回调。
- 首版主项目与 Mod API 仍可在同一 DLL 中，用命名空间和可见性区分稳定 API 与内部实现。
- 管理器自身升级属于宿主与部署流程；不能假定与普通 Mod 一样可以在当前进程热替换。

依赖：`Backend.Common`。需要生成代码时，以 Analyzer 方式引用 `.Analyzer`。

**4. StArray.ModManager.Backend.Common：跨平台接入契约与基础机制**

这是主项目、平台和可选后端之间的底层依赖。

职责：

- 定义目标应用信息、进程架构、模块信息、探测结果与支持能力等基础模型。
- 定义平台原生库、模块枚举、符号/RVA 解析、内存访问和 Hook 等服务契约。
- 提供原生库解析请求与回调链的基础机制：每个导入程序集一个运行时解析入口、多个搜索回调；注册与平台装载实现分离。
- 定义可选 App 后端的探测、会话初始化和释放契约。
- 提供小型能力查询机制，使 Mod/管理器按需使用反射、调度或图形等能力。
- 放置可脱离 OS 和引擎测试的算法，例如字节模式匹配和元数据描述模型。
- 放置通用原生互操作属性，供平台实现、后端及 Analyzer 共同使用。

建议内部目录：

```text
Abstractions/     App、平台服务与后端会话契约
Capabilities/     可选能力的契约与查询
Interop/          地址、模块、符号、内存与 Hook 契约
Metadata/         可选托管元数据契约
Algorithms/       无 OS 依赖的通用算法
```

边界：

- `Domain`、`Assembly`、`Type`、`Method`、对象模型都属于可选托管能力，不是每个 App 必须实现的接口。
- 渲染、输入、主线程调度和逐帧通知也属于可选能力。
- Hook 服务返回有所有权和释放语义的句柄；主项目用 Mod 作用域包装这些资源。
- 原生库装载、改页权限等 OS 细节由平台实现。
- 不放 ModLoader、Mod 配置格式、管理器页面、Unity 类型或各类无归属 Utils。
- 通用日志可使用稳定的日志抽象；文件、控制台、logcat 等输出在上层或平台装配。
- 同一概念只维护一份契约；既不依赖主项目，也不依赖具体平台或 Unity。

依赖：基础类库及确有需要的稳定抽象，不引入具体渲染或 Hook 引擎作为必选依赖。

**5. StArray.ModManager.Backend.Unity：Unity 适配**

职责：

- 探测 Unity，以及 Unity 使用的 Mono / IL2CPP 后端，等待游戏运行时就绪。
- 实现程序集、类型、方法、字段和对象等运行时访问能力。
- 实现参数封送、返回值拆箱、字符串、数组、GC 根与线程附着。
- 统一 Mono 与 IL2CPP 的公共操作，同时允许显式查询实现差异。
- 提供 UnityEngine 类型包装、Unity 对象访问和 Unity 专用 Hook 定位。
- 提供真正基于 Unity 生命周期的调度与主线程接入。
- 提供 Unity 元数据/存根生成，以及 Unity 专用代码生成属性。
- 放置 Unity UGUI 对象、控件、布局、绑定与销毁的引擎级实现。

建议内部目录：

```text
Detection/        Unity 和游戏运行时探测
Mono/             Unity Mono 适配
Il2Cpp/           Unity IL2CPP 适配
Interop/          Unity 专用属性、调用与 Hook 解析
Metadata/         游戏元数据与存根生成
UnityEngine/      Unity 类型包装
Scheduling/       Unity 生命周期和主线程调度
UI/               Unity UGUI 能力
```

边界：

- 通过 Common 的服务装载原生模块与安装 Hook，不直接引用 `.Windows` 或 `.Android`。
- 不扫描 Mods 目录，不依赖 `IModPlugin`，不管理插件启用状态。
- Unity 更新循环与平台渲染循环分开；ImGui Render 不充当 Unity Update。
- UGUI 的 Unity 对象操作归此模块；Android Activity、IME、系统触摸事件仍归 Android。
- 存根工具生成元数据/包装程序集。若要把工具作为 Mod 展示，由主项目或示例提供入口，避免后端反向依赖 Mod API。
- 普通 C# App 不通过此模块才能使用；Unity 只是可选适配。
- 当前按用户指定将 Mono/IL2CPP 放在此模块。将来出现非 Unity 的 Mono 复用需求，再提取独立运行时适配层。

依赖：`Backend.Common`；编译期 Analyzer 在生成器迁移后再按需接入。

实施状态：运行时绑定/反射、对象/字符串/数组、GC 根、基本 Unity 类型、已加载运行时探测和显式 Update 主线程调度已实现，具体接口与 ABI 边界见 [Unity 后端](docs/zh/UNITY.md)。当前实现不引用 Analyzer；旧源码生成器、完整存根工具和完整 UGUI 尚未迁移。

**6. 平台模块的共同职责**

每个平台模块都是该平台的启动与装配入口，负责创建平台服务、选择宿主策略、注册可选 App 后端，再启动主项目 Host。

第三方 .NET 程序也可以直接通过主项目的 Hosting API 嵌入 Host。基础 Mod 管理不要求引用某个具体平台项目，平台原生能力按需注册。注入式 Bootstrap 与原生嵌入桥都适配同一套 Host API。

平台接入不假设目标是 Unity，也不把“成功注入”与“后端已就绪”视为同一状态。

共同建议内部目录：

```text
Bootstrap/        原生/托管入口、宿主策略与服务装配
Interop/          OS API 声明与封装
NativeLibraries/  平台原生模块装载与解析
Memory/           平台内存与页面权限
Hooks/            Hook 引擎适配
Input/            可选输入接入
Rendering/        可选图形与覆盖层驱动
Dialogs/          可选文件选择等系统交互
native/           原生宿主及桥接源码
```

平台项目仅硬引用主项目与 Common。Host 根据明确配置装载可选后端提供程序集，并共享 Common 的契约类型；避免启动时无差别扫描所有 DLL。Unity 产品发行包可以附带 Unity 后端，但普通 App 发行包不要求携带它。主项目和 Common 不反向引用平台。

**7. StArray.ModManager.Android**

技术方向已更新：平台项目使用现代 `.NET for Android / net11.0-android` 类库和 Android C# 绑定提供系统服务；最终交付需要完整 AAR，让 Java/Kotlin/Unity 宿主能通过 Java 门面启动运行时并接入管理器。它应携带 Java facade、托管程序集和选定运行时依赖，不构建独立 APK。当前预览包选择 CoreCLR（.NET 11）；Mono（.NET 10）仍是独立打包变体的评估方向，基础类库当前生成的 Manifest-only AAR 只是中间产物，不满足交付目标。

- Java/Kotlin/Unity 宿主使用 AAR 中的 Java 门面初始化所选运行时，再加载随包托管程序集并调用 Host API；仍须验证运行时初始化与 Java.Interop 接线。
- .NET Android 合作应用也可复用已有运行时和 C# API；不得在同一宿主进程重复启动不兼容的第二个 CLR。
- 通过 Common 平台服务接入，主项目不引用 `Android.Runtime` 或 `Android.*`。
- 当前自嵌 CoreCLR 不自动具有 .NET Android 绑定的初始化环境；Java.Interop、Java 注册和原生支持库需要配套验证。
- 平台 TFM 当前为 net11.0-android；宿主运行时和发布组合仍须验证外部 Mod 动态加载、依赖解析、ALC 回收、代码生成与 Hook 回调。

- 默认交付 Android 接入类库及完整配套 AAR，不创建独立应用；AAR 包含 Java 接入层、托管程序集、选定 runtime 和必要原生依赖。
- 负责 Activity/SurfaceHolder 生命周期、Android 目录与权限相关 API。
- 通过完整 .NET for Android 应用运行时承载管理器，提供 Seam 等 Hook 引擎适配；自制 CoreCLR/JNI 引导器不作为此项目的默认路径。
- 提供 Android 模块装载、内存操作、日志与系统文件选择。
- 通过 Android 绑定接入触摸、IME、键盘与可选 EGL/OpenGL ES 或 Vulkan；输入功能仍需独立实现和设备验证。
- ImGui 平台接入优先复用 ImGui4net 自带的 Android 后端；OpenTK 承接需要的 OpenGL/OpenGL ES 调用。目标 Activity、Surface、输入与 EGL Hook 的接线由 Android 适配完成，避免重复维护同等功能的 Android 后端。其他图形 API 的支持单独验证。
- 托管生命周期桥接收宿主 Activity 与现有 SurfaceHolder，不写死 UnityPlayerActivity。
- Unity UGUI 迁到 Unity 后端，不因旧文件位于 Android 就继续归 Android。

建议布局：

```text
StArray.ModManager.Android/
  StArray.ModManager.Android.csproj
  Hosting/        应用私有目录、logcat 与服务装配
  Interop/        Activity/SurfaceHolder 与 ANativeWindow SafeHandle
  Rendering/      EGL/Vulkan 接入
  native/         历史 CMake/原生源码，仅作迁移参考
```

Android 平台项目通过 Common 引用托管 Seam；旧 `native/` CMake 文件不参与默认构建。`tools/package_android_coreclr_aar.sh` 已提供预览组包阶段，将引导应用发布输出中的托管程序集、Java 接入门面及 CoreCLR 原生依赖按 ABI 组合；普通 Java/Unity 宿主的运行时启动链仍待验证。构建需要匹配目标 SDK 的 Android workload；运行时和设备验证边界见 [Android 接入](docs/zh/ANDROID.md)。

**8. StArray.ModManager.Windows**

- 提供 Win32、PE 模块、导出符号、内存保护与原生库装载。
- 提供 Seam 等 Hook 引擎适配。
- 接入外部注入器或内嵌 CLR 宿主；Corehold 可作为一种宿主适配。
- 提供窗口消息、键鼠输入、系统文件选择与图形 Hook。
- 各图形 API 独立实现和声明支持状态；初期可迁移现有 D3D11 完整链路。
- 普通 .NET App 的启动方式按目标 CLR 版本选择，不能固定要求通过 winmm.dll 注入。

**9. StArray.ModManager.Linux**

- 提供 POSIX、ELF 模块、`dlopen/dlsym`、`mmap/mprotect` 等系统接入。
- 为目标架构选择并验证 Hook 引擎，通过 Common 暴露一致的资源句柄。
- 提供 Linux 原生宿主/加载入口，以及目标需要的窗口、输入与图形接入。
- X11、Wayland、OpenGL、Vulkan 按实际实现分开声明能力，不预设一套 Hook 覆盖所有桌面环境。
- 先贯通应用启动和原生 Mod 能力，再增加窗口/覆盖层适配。

**10. StArray.ModManager.iOS**

当前仅保留 Stub 和支持状态说明。暂不实现原生宿主、图形 Hook、输入或运行时装载。

不因目录存在就声明 iOS 可用；宿主方案、AOT 与动态加载边界在实际支持 iOS 时单独评估。普通桌面构建不要求安装 iOS 工作负载。

**11. StArray.ModManager.Analyzer**

- 生成原生函数绑定、Hook 安装/释放包装及后端类型包装代码。
- 提供编译期签名、调用约定、partial/static、目标信息与返回值等诊断。
- 通过类型元数据名称识别属性；不运行目标 App，不探测当前进程。
- 通用属性在 Common，Unity 专用属性在 Unity 后端，Mod 入口属性在主项目。
- 作为编译期依赖，使用 `OutputItemType="Analyzer"` 与 `ReferenceOutputAssembly="false"`。
- 增加基于 GeneratorDriver 的生成结果与诊断测试，不只依赖运行时 Hook 冒烟测试。

依赖：Roslyn 等编译期组件，不反向引用任何运行时项目。

**12. 运行时依赖关系**

箭头表示编译期项目引用：

```text
主项目 --------------------------> Backend.Common
Backend.Unity -------------------> Backend.Common
Android / Windows / Linux -------> 主项目
Android / Windows / Linux -------> Backend.Common
iOS -----------------------------> 暂无实现

Backend.Unity 由 Host 按配置装载，通过 Common 契约注册；没有平台硬引用。
Analyzer 仅由需要代码生成的项目以编译期分析器方式使用。
普通 Mod 引用主项目；Unity Mod 额外引用 Backend.Unity。
```

未来增加 `Backend.DotNet` 等后端时沿用上述方向，不让主项目增加对每种目标 App 的硬编码分支。原生 C/C++ App 可直接使用平台原生服务，存在额外应用语义时再添加专门适配。

**13. 启动与宿主策略**

```text
目标 App 的接入点
  -> 平台 Bootstrap 选择兼容的托管宿主策略
  -> 创建平台原生服务
  -> 启动 ModManagerHost
  -> 按配置探测并注册可选 App 后端
  -> 等待 Mod 所需能力就绪
  -> 加载满足条件的 Mod
  -> 按需启用管理界面/覆盖层
```

- 原生 App 可以通过平台原生宿主嵌入 CoreCLR，从而运行 .NET Mod。
- 现代 .NET App 优先考虑在兼容的现有 CLR 中接入，先检查管理器 TFM 与目标运行时版本。
- .NET Framework、Mono 和旧 .NET 目标需要明确的独立宿主/兼容策略，不能直接将 net10 管理器加载进去。
- C# 编写的 NativeAOT App 按原生目标接入，不能仅根据开发语言假定存在可用的托管反射运行时。
- 同一进程中不能盲目重复初始化另一个 CoreCLR；宿主失败需要清晰诊断。
- Unity Mono/IL2CPP 后端用于访问游戏运行时，与承载管理器自身的 CLR 是两个概念。
- 首版沿用 .NET 10 作为管理器的候选基线；跨目标兼容策略在搭建项目文件时落实。

**14. 需要优先落实的工程规则**

1. 元数据探测尽量不执行 Mod 代码，避免仅扫描目录就运行构造函数或静态初始化器。
2. 每个 Mod 有明确资源所有权；卸载先阻止新回调、等待执行中的回调退出，再释放 Hook/订阅/任务并卸载 ALC。
3. 缓存、生成的委托、原生回调和事件均纳入卸载设计；不承诺任意 Mod 无条件热卸载。
4. Host、后端会话、Mod、管理界面各自维护生命周期，使用状态与能力决定是否就绪。
5. 原生 API ABI、进程架构与系统版本显式检查；不使用一个静态全局 HookHelper 管理所有所有者。
6. 契约程序集显式共享，Mod 私有依赖保持隔离；不同路径的同名 DLL 不自动视为同一实例。
   后端会话与 Mod 使用不同生命周期；后端装载上下文共享 Common，Mod 上下文共享所使用的稳定 API 契约。
7. 原生依赖按平台/架构发布并显式解析；渲染器与托管绑定共享正确的 ImGui 实例。
8. 本地打包与 CI 使用相同的依赖清单和产物布局。
9. 默认构建不复制文件到游戏目录、不自动注入或启动目标 App；部署使用显式开发命令。
10. 首版不预先增加所有潜在 Backend 与 UI 框架，先验证一条原生 App 链路和一条 Unity 链路。
11. 插件格式由包描述和加载器确定，不凭 `.dll` 后缀区分原生与托管插件；未来原生插件使用版本化 C ABI。

**15. 建议实施顺序**

1. 固定目录、构建配置、依赖方向和基本命名；建立 Common 的最小契约与主项目 Host。
2. 完成一个普通原生测试 App 的接入、日志和简单 .NET Mod 加载，验证主项目脱离 Unity 可用。
3. 贯通平台原生库、Hook、资源回收和卸载测试。
4. 接入 Unity Mono/IL2CPP 后端，迁移对象访问、线程管理及存根能力。
5. 迁移配置、安装更新、管理界面和可选覆盖层；调整 Android UGUI 归属。
6. 按相同契约扩展普通 .NET App 适配、Linux 能力和其他插件格式；iOS 继续保留 Stub。

迁移按能力和调用链进行，不按旧目录整批复制。旧源码暂留作行为与回归测试参照。

**16. CLI 目标的接入方式**

CLI 是目标 App 的交互方式。主项目提供无界面 Host 模式，平台 Bootstrap 提供启动入口，运行时或应用专用后端按需注册，不必新增 `Backend.Cli`。

启动方案：

- 能修改目标源码时，在 `Main/main` 的业务逻辑开始前启动 Host，正常退出时显式等待停止与资源清理。
- 对兼容的现代 .NET 目标，可评估 startup hook 等早期接入点；具体支持范围取决于运行时版本、目标 TFM 与发布方式。
- 对原生目标，由 Windows/Linux 等平台提供早期原生加载入口和托管宿主，确保必要 Mod 在目标业务开始前完成初始化。
- 外部 Launcher 可以选择配置、准备接入环境、启动目标和传递退出状态。若只包装子进程而未把 Host 装载到目标进程，只能提供外部进程管理能力。
- Launcher 的命令形式可为 `modmanager run --profile tool -- tool.exe args`，目前仅为设计示意。

输入输出约定：

- 默认不读取目标 stdin，不写入 stdout，也不占用 stderr。
- 日志默认写独立文件；用户显式开启终端诊断后，才使用 stderr 等约定输出。
- 保持目标的参数、工作目录、环境和标准流重定向语义；配置和 Mods 目录由 profile 明确指定。
- 后台管理可用本地 IPC 接入外部控制工具，避免与目标抢占终端。
- 启动环境中的注入设置可能被子进程继承；使用目标匹配策略限制范围，默认不自动扩展到全部子进程。

生命周期约定：

- 基础能力由启动、事件/请求和停止驱动，无需固定帧循环。
- 必要 Mod 在业务启动前就绪；后台更新检查、扫描或界面初始化不阻塞每次短命 CLI 调用。
- 正常退出走可等待且有时间上限的停止流程；进程退出通知仅用于补充清理，不作为可靠的异步卸载入口。
- 保留应用取消与退出码语义。启动器转发 Ctrl+C/信号时，区分终端进程组已经投递的信号，避免重复转发。
- 崩溃或强制终止时不能保证执行 Mod 卸载回调。
- 扩展目标的子命令、参数解析或业务事件，需要目标开放扩展点或应用专用适配器；Host 只提供承载机制。

模块归属：主项目 `Hosting` 负责无界面生命周期与 Mod 管理；平台 `Bootstrap` 负责目标接入；外部 Launcher 可放在 `Remake/tools`；Unity 后端不参与普通 CLI 的必要启动链。

最小验证链路：一个现代 .NET CLI 与一个原生 CLI，分别验证启动、Mod 初始化、业务执行、停止和退出码，再检查 stdin 管道、stdout 原样输出、快速退出、异步 Main 与 Ctrl+C。实现这些链路时增加相应集成测试。

**17. 第三方程序主动嵌入的 SDK 设计**

将主动嵌入作为标准接入路径。第三方控制管理器实例的配置、启动和停止；平台注入器作为另一种入口复用同一套 Host API。宿主与 Mod 使用不同的公开接口。

| API 面向对象 | 提供的能力 | 建议归属 |
| --- | --- | --- |
| 第三方宿主程序 | 创建、配置、启停、Mod 操作、状态快照与事件 | 主项目 `Api/Hosting` |
| Mod 作者 | 生命周期、日志、配置、可选应用能力与资源作用域 | 主项目 `Api/Mods` |
| 平台与后端作者 | 原生服务、探测、后端会话与可选能力实现 | `Backend.Common` |
| C/C++ 等原生宿主 | 版本化 C ABI、句柄、回调与明确的内存所有权 | 共用 ABI 头文件与平台原生桥 |

Host 生命周期采用实例 API：`CreateBuilder -> Build -> StartAsync -> StopAsync -> DisposeAsync`。构建对象只做装配和验证，扫描、插件执行、Hook 安装和后台工作在显式启动后发生。

接口按实例设计，但首版可以明确限制为每进程一个活动 Host。进程级 CLR、Hook 引擎和原生库由专门服务协调，不能因为接口可实例化就承诺完整的多 Host 隔离。

宿主可提供或覆盖的内容包括配置路径、日志、平台服务、后端提供者、调度器、应用服务以及 UI 接入。基础 SDK 的公共 API 与必要运行时依赖不绑定 ImGui、Unity 或具体 Hook 引擎。前端应作为可选程序集/包装配；当前八个模块目录暂时保持，具体前端项目在实现时按此边界组织。

资源与线程约定：

- SDK 创建的服务默认由 SDK 释放；宿主传入的对象默认由宿主释放，所有权转移需要显式声明。
- 原生句柄和回调按 Host/Mod 所有权释放，禁止停止一个 Host 时无差别禁用进程内其他组件的 Hook。
- SDK 不调用进程退出 API、不主动创建控制台、不占用标准流，也不关闭宿主的 UI 或日志系统。
- 宿主调用线程、Mod 执行线程和状态通知线程需要明确约定；需要主线程的能力通过显式调度器执行。
- 用户回调在内部锁外执行，避免插件和宿主回调重入时死锁。
- Host 的启停和 Mod 操作有明确状态机、取消与并发规则；停止后不再产生新的后台任务或事件。

对宿主暴露稳定的 Mod ID、不可变状态快照、操作结果与诊断。主要入口可形如 `host.Mods.EnableAsync(id)`、`DisableAsync(id)` 和 `GetSnapshot()`；不将内部可变 ModEntry、ALC 或原始插件实例作为主要控制协议。

宿主可显式向 Mod 发布自己的应用服务接口，例如 `IMyApplicationApi`。这些接口放在稳定契约程序集中，并登记为共享契约，避免插件额外加载副本导致类型身份冲突。默认不将宿主整个私有依赖容器直接暴露给插件。

.NET 宿主直接使用与其运行时兼容的托管 SDK。原生宿主通过平台桥启动或接入兼容 CLR，C ABI 转发到同一套托管 Host 实现，避免两套管理逻辑。

原生 ABI 至少明确：

- opaque Host/操作句柄；不跨 ABI 暴露 CLR 对象或托管异常。
- ABI 版本，以及可扩展结构体的 `size/version`。
- 固定宽度字段、UTF-8 字符串与显式长度。
- 错误码与可读取诊断；分配和释放发生在约定的同一边界。
- 回调线程、用户上下文指针、取消注册与停止后的回调约束。

外部 CLI/IPC 控制适配同一套 Host 操作服务，安装、启停和状态逻辑仅实现一份。

Host SDK、Mod API 和原生 ABI 分别声明兼容版本。基础包与平台/后端扩展的兼容关系由包元数据校验。未来确有独立发布与依赖需求时，可从已经明确的 `Api/Hosting` 与 `Api/Mods` 边界提取独立项目。

**18. 现有 Mod API 的兼容与迁移约束**

用户要求：尽量兼容现有 Mod API，同时允许必要的 API 更改。优先保持常用源码用法，尽力支持已有 Mod DLL 直接加载；可为通用宿主、生命周期、资源所有权或运行时适配等实际需求更改 API。每项更改需记录理由、影响范围、替代用法以及是否需要重新编译；源码、二进制与行为兼容情况分别记录，不承诺全部旧 DLL 无条件兼容。

基线以当前实际公开源码、已发布程序集元数据和代表性旧 Mod 为准；README 中已过时的签名不作为实现依据。迁移前固定基线，对命名空间、类型名、构造重载、成员签名、泛型约束、字段/属性形态、枚举值和调用约定逐项评估保留或迁移，不将其全部冻结为不可更改。

优先兼容范围：

| 范围 | 需要保留或适配的现有 API |
| --- | --- |
| 插件入口 | `StArray.ModManager.Runtime.IModPlugin` 的元数据属性、`Dependencies`、`OnLoad()`、`OnUnload()`、`OnBackgroundGUI(ImDrawListPtr)`、`OnForegroundGUI(ImDrawListPtr)`；`ModEntryPointAttribute(Type)` |
| 设置与检查器 | `Runtime.IModSettings.OnGui()`、`Runtime.IModSettingCustomDraw.DrawInspector()`；`Inspector.ModInspector.Draw(object)`、`GetSettingMembers(Type)` 及其公开嵌套类型；现有 `ModSetting*Attribute` 的全部构造重载与命名属性；`Hotkey` |
| Hook 与原生导入 | `Hooks.NativeHookAttribute` 的符号、RVA、解析器模式；`Hooks.UnmanagedHookAttribute` 的构造重载及命名属性；根命名空间的 `NativeImportAttribute`；`Runtime.IHook` 与 `HookHelper` 的现有入口 |
| 生成代码 | `InstallHooks(): bool`、`UninstallHooks(): void`、`方法名Original(...)`；已有生成代码使用的静态调用目标 |
| Unity 运行时访问 | `RuntimeAbstractions.RuntimeManager/RuntimeBackend`、`IAppDomain/IRuntimeAssembly/IRuntimeClass/IRuntimeMethod/IRuntimeField`、`RuntimeObject` 与泛型版本、`RuntimeArray` 与泛型版本、`RuntimeString`、`UnmanagedObject`、`RuntimeHelpers` 以及类型/成员包装属性 |
| 行为调度 | `Behaviours.GameBehaviour`、`BehaviourManager` 的现有公共入口与生命周期回调 |
| 常用工具 | `Manager.Logger`、`Runtime.Patching.CodePatcher/AsmInstruction`、`NativeFuncResolver`、`Native.DL` 等现有公共工具 |

契约演进规则：

- 优先保留 `OnLoad()` 等常用旧签名；新上下文、异步初始化或其他能力优先通过新契约或可选接口提供。确需修改旧入口时，给出替代签名、适配方式和重新编译要求。
- 旧接口新增必选成员或更改已有成员属于明确的破坏性变更，按 API 版本记录；适配成本合理时提供兼容层。
- 实现可以迁移到 Common、Unity 后端或新服务，但不因物理目录变化随意更改旧类型的公开全名。
- 优先为 `HookHelper`、`Logger`、`RuntimeManager`、`BehaviourManager` 等提供静态兼容门面，内部转接实例服务；无法正确映射到新生命周期和资源归属的入口允许调整，并说明迁移路径。首版每进程一个活动 Host 的约定也适用于保留的旧入口。
- 资源归属需要通过明确登记或上下文绑定识别；原生回调线程未必携带 `AsyncLocal` 状态，不能只靠它推断所有者。
- Analyzer 同时识别保留的旧属性与新扩展契约。旧 DLL 已含生成代码，只升级 Analyzer 不能修复其既有二进制引用。

程序集边界：

- 旧 Mod 引用的程序集名为 `StArray.ModManager`；不在同一部署中放置另一个具有相同程序集身份的“Compat DLL”来冒充独立类型来源。
- `TypeForwardedTo` 仅用于类型全名和成员契约保持一致的程序集移动；更改接口形态、命名空间或参数时使用显式适配，不能靠转发自动转换。
- 契约程序集、实际类型转发目标及需要共享的图形绑定程序集明确纳入 ALC 共享规则，避免 Mod 目录中的副本形成第二份类型身份；新版采用 ImGui4net，旧版 ImGui.NET 仅在明确提供旧二进制兼容时纳入兼容层。
- 旧 `IModPlugin` 的公开签名直接依赖 ImGui.NET 1.91.6.1，新版切换 ImGui4net 后不假定其类型或原生 ABI 等价。允许将 GUI 回调拆到可选接口并要求相关 Mod 迁移、重新编译；若提供旧二进制适配，需专门验证绑定布局与上下文，不能为了兼容任意混装两套图形绑定。
- 不为强求全部旧 DLL 二进制兼容预先锁定程序集拆分。若提供独立兼容发行方案，可将原名留给兼容门面，纯 Host 实现使用独立程序集身份；若采用新契约，则明确旧 Mod 的迁移与重新编译要求。项目可在现有八个模块目录内细分，具体项目文件在实施时落实。
- 依赖方向必须保证新 Host/Common 不反向依赖兼容门面；兼容适配器由发行包或宿主显式注册。

行为与数据兼容：

- 保留旧 Mod 发现方式，包括程序集级入口标注和无独立 manifest 的旧插件；新包格式不成为所有旧 Mod 的强制迁移条件。
- 保持 Mod ID、依赖标识、启用状态与 `settings.json` 的可迁移性。必要转换需要有版本与备份策略，不静默丢弃旧设置。
- 保留插件定位同目录资源的用法；改变加载路径、文件映射或资源布局时，必须验证 `Assembly.Location` 等现有用法。
- 旧 GUI 接口在提供兼容 ImGui 前端时派发；无界面 Host 不伪造 GUI 回调。确实依赖 Unity 或图形能力的旧 Mod 仍需要相应能力。
- 旧 Behaviour 更新由 Render 驱动；改成真正 Unity Update 会改变线程和时序，应通过兼容调度或明确的迁移规则处理。新 API 可以显式选择 Unity 生命周期。
- .NET for Android、CoreCLR 等宿主差异不由 API 名称兼容自动解决，动态加载、生成代码、原生回调和卸载需在各支持配置验证。
- 无法兼容的调用返回明确诊断与迁移建议，修复旧缺陷时记录必要的行为变化。

兼容验收分开建立：

1. **源码夹具**：用新引用与新 Analyzer 编译代表性旧 Mod，分别记录原样编译通过项与按迁移指南修改后通过项，检查入口、属性、生成 API 和公共工具用法。
2. **二进制夹具**：使用旧工具链预先编译的 Mod DLL，在重制宿主中直接加载，不能在测试时重新生成它。
3. **行为与数据夹具**：检查发现、依赖、设置恢复、GUI 派发、Hook 原函数调用、调度时序、资源释放和重载。

LevelDebugger 等现有 Mod 可作为回归样本，但测试与默认构建不依赖开发者本机游戏目录。上述条目是实施与验证计划，当前尚未生成兼容程序集或完成兼容性测试。

**19. ImGui 前端的启用与显示条件**

通用 Host 默认无界面。ImGui 是显式选择的可选前端，既可由平台图形 Hook 驱动，也可由宿主主动提供绘制回调、设备和绘制目标。加载 Mod、发现 Unity 后端、拥有 Activity/窗口或使用 .NET for Android，均不会单独触发 ImGui 初始化或显示。

管理面板实际出现需要同时满足：

```text
Host 已启动且明确启用 ImGui 前端
  AND 存在可用的图形接入与有效绘制目标
  AND ImGui 与对应渲染后端初始化成功
  AND 管理面板 Visible=true
  AND 当前收到有效绘制帧
```

补充约定：

- 通常显示的是目标 App 画面中的 ImGui 面板/覆盖层。创建独立系统窗口需要单独的窗口宿主或外部管理工具，不由 ImGui 自动完成。
- 平台注入发行包可以在其默认配置中选择 ImGui 前端并设置启动可见；第三方 SDK 与 CLI profile 默认不启用。界面选择来源需要明确。
- 对已有图形应用，由受支持的 Hook 或宿主绘制接入提供帧。纯 Win32/GDI 或仅使用 Android 原生控件的页面仍需要专门图形适配，不能从“有界面”推断 ImGui 可用。
- 设备、Surface 或窗口尚未就绪时，前端保持等待状态；初始化失败可关闭该可选前端并报告诊断，不使普通 Mod 生命周期停止。明确要求该图形能力的 Mod 根据能力就绪状态处理。
- `Visible` 只控制管理面板。隐藏管理面板不卸载 Mod；Mod HUD/前景/背景绘制由独立配置与绘制能力决定。
- 显示与可交互分别判断。键鼠、触摸、焦点与 IME 由输入适配提供；缺少输入时可报告不可交互或使用明确的只读模式。
- 快捷键、触摸入口或宿主 API 可以控制面板可见性，具体触发方式由宿主配置；不在通用核心中固定某个按键。
- 使用宿主已有 ImGui 上下文时明确其所有权和兼容版本，SDK 不销毁宿主拥有的上下文。
- 无界面 CLI 默认只运行 Host 与 Mod，可由外部工具经 IPC 管理；如需窗口，须另行注册独立窗口前端或连接外部管理界面。

上述为重制规划，当前尚未实现其前端状态机或启用 API。旧版的自动覆盖层启动行为不等同于重制版 SDK 的默认行为。

具体绘制栈采用：管理界面 C# 代码 -> ImGui4net -> 配套图形/平台后端 -> 目标绘制 Surface/交换链。OpenTK 用于 OpenGL/OpenGL ES API 调用，并可在其支持的桌面环境提供窗口和图形上下文。依赖版本、ImGui4net 配套原生库、架构与 ABI 一起固定和发布；不沿用旧 ImGui.NET/cimgui 二进制组合的默认假设。

| 平台/接入方式 | 初期采用的显示 API 与绘制时机 |
| --- | --- |
| Windows 主动接入/独立窗口 | ImGui4net + OpenTK OpenGL 路径，使用宿主提供的上下文或按需创建桌面窗口；输入在前端适配 |
| Windows 注入 | 使用目标实际图形 API；现有 D3D11 接入作为专用适配迁移，通过 Present Hook 驱动 ImGui4net 前端。OpenTK 不代替 D3D11 图形后端，也不强行切换目标渲染 API |
| Android 主动嵌入 | 使用 ImGui4net 自带 Android 后端；根据后端需求用 OpenTK 调用 GLES，由宿主提供兼容的 Surface/上下文和生命周期，具体接线按选定版本实现 |
| Android 注入 | 复用 ImGui4net 自带 Android 后端，Android 平台桥接目标 EGL/OpenGL ES 与输入；例如在 `eglSwapBuffers` 时机驱动绘制 |
| Linux 图形应用 | ImGui4net + OpenTK OpenGL 路径；窗口系统和已有上下文按实际支持接入。Vulkan 为独立图形适配，不由 OpenTK 的 OpenGL 绑定替代 |
| 已使用 ImGui 的合作宿主 | 使用 ImGui4net 的前端 Draw 入口；版本、原生实例和 ABI 一致时可借用现有上下文，宿主继续提交绘制，无需 Hook |

.NET for Android 提供 Android API 绑定；ImGui4net 提供界面绑定及自带的 Android 后端；OpenTK 提供选定的 GL/GLES 调用。平台层仍负责 Surface、上下文、输入、生命周期与 Hook 接线。若选择 GLSurfaceView 作为绘制承载，其透明叠加和输入路由需与所用后端一起验证，不固定为所有 Android 宿主的必选入口。

公开 API 草案分三层，具体名称和签名尚未实现：

- **Host 控制面**：`host.Ui.Show()`、`Hide()`、`Toggle()`，以及可用状态和请求可见状态。调用只提交显示意图，实际绘制在渲染线程的下一次有效帧执行；未注册前端时返回明确的不可用结果。
- **前端装配**：`UseImGuiFrontend(...)` 注册可选前端；合作宿主可以调用 `frontend.Draw()`，将管理面板绘制嵌入自己的 ImGui 帧。
- **平台驱动**：在可选 ImGui 前端/图形适配程序集内实现设备初始化、开始帧、draw data 提交和销毁。ImGui 专用接口放在该层，Common 和基础 Host API 不暴露 ImGui 或图形设备类型。

`Show()` 不创建系统窗口或安装 Hook。平台驱动可以使用 Hook，也可以直接使用宿主提供的绘制机会；独立窗口前端可在支持的桌面平台使用 OpenTK 提供窗口与渲染宿主。优先复用 ImGui4net 的后端，按 GL/GLES 和已有 D3D11 接入的实际需要补充小型适配，不预先设计覆盖所有图形 API 的统一大接口。基础 Host/Common 不引入 ImGui4net 或 OpenTK 作为必选依赖。

**20. Mod 搜索路径与自定义发现**

Mod 来源与目录布局由宿主配置。核心不写死游戏目录、工作目录或 Android 公共存储路径。常见场景提供单目录和多目录快捷配置，特殊布局通过自定义来源适配。

API 草案：

```csharp
var builder = ModManagerHost.CreateBuilder()
    .AddModDirectory(Path.Combine(appDirectory, "Mods"))
    .AddModDirectory(Path.Combine(userDataDirectory, "Mods"))
    .UseModInstallDirectory(Path.Combine(userDataDirectory, "Mods"));

// 特殊目录布局或非文件系统来源可注册实现统一发现契约的来源。
builder.AddModSource(customSource);
```

名称与签名尚未实现。`IModSource` 等发现契约属于主项目的 Mod API/加载服务，不把 Mod 包管理职责放进 Common。

规则：

- **多个搜索根**：可以同时使用应用自带目录、用户目录与开发输出目录，各来源可配置扫描深度、过滤和显式优先级。扫描深度默认有限，保留现有每 Mod 一个子目录的布局适配。
- **相对路径**：按宿主显式指定的路径基目录解析，profile 加载器可以使用配置文件所在目录作为基准。启动时规范化为绝对路径，不跟随运行中变化的当前工作目录。Mod 内部入口与资源相对其自身包目录解析。
- **发现规则**：默认目录发现器识别约定包布局和旧 Mod 入口；第三方可用来源实现返回统一的 Mod 描述及加载位置，接入自有 manifest 或其他布局。扫描依赖 DLL 不等于将其识别为独立 Mod。
- **重复与冲突**：同一加载位置先去重。同 ID 的不同候选默认报告冲突，允许宿主显式指定来源或配置按优先级选择；记录未选中候选，不依赖文件枚举先后。同 ID 版本选择需要满足依赖约束，搜索次序不直接决定加载次序。
- **读写分离**：搜索根可以只读。安装目录、Mod 数据目录、缓存和管理器配置目录分别指定；更新器不会因发现某个 Mod 就默认覆盖其来源，替换与重启更新遵循来源的写入策略。
- **程序集隔离**：Mod 搜索目录仅用于发现，不自动加入所有 Mod 的 DLL 解析路径。私有依赖、显式共享契约与已解析的跨 Mod 依赖按加载策略处理，避免偶然使用另一个来源中的同名程序集。
- **Android 来源**：普通文件目录由目录发现器处理；SAF 文档树和 `content://` 由 Android 来源适配器读取，必要时导入适合当前运行时加载的本地目录。URI 不直接当作文件路径，授权与读取能力由 Android 适配提供。
- **重新扫描**：宿主可在受控操作中重新扫描来源；发现、选择候选与加载是分开的阶段，修改搜索路径不隐式卸载或切换正在运行的 Mod。

上述为配置与扩展契约规划，尚未实现对应 API 或扫描器。

**21. 同一托管程序集的多个原生库搜索回调**

保留现有 `StArray.ModManager.Native.NativeLibraryResolver` 的核心能力。当前实现为每个程序集安装一个 .NET `DllImportResolver`，然后通过 `ResolveRequested` 事件按订阅顺序逐个询问多个回调；首个非零句柄返回，全部返回零则交回默认解析，单个回调异常不阻断后续回调。此能力同样用于重制版。

解析链面向声明 P/Invoke 的程序集：一个管理器/后端 DLL 内可同时声明多个原生库导入，由不同回调分别处理运行时库、Hook 引擎、图形库和其他依赖；一个回调也可以处理多个库名。若导入声明在 ImGui4net 或其他依赖程序集中，接线必须针对真正声明导入的程序集。

```text
某托管程序集中的 DllImport / 生成式原生导入
  -> 该程序集的统一运行时解析入口
  -> 回调 A：宿主已加载模块
  -> 回调 B：平台/后端的专用库
  -> 回调 C：明确的原生库目录或 RID 路径
  -> 全部未命中：默认运行时解析
```

重制 API 可以在现有 `Install(Assembly)` / `ResolveRequested` 的基础上，增加按程序集和所有者注册的入口（名称与签名为草案）：

```csharp
IDisposable Register(
    Assembly importingAssembly,
    NativeLibrarySearchCallback callback,
    int priority = 0);
```

规则：

- **一个运行时入口，多个业务回调**：同一程序集不重复调用 `NativeLibrary.SetDllImportResolver` 抢占注册。对自行安装的解析入口幂等；安装成功后才登记。已有第三方解析入口时明确报告并由宿主协作接线，不擅自覆盖或假设能获取原 delegate。
- **请求上下文**：提供原始库名、声明程序集以及 `DllImportSearchPath?`；允许回调匹配库名/导入程序集，避免全局处理器误抢其他 Mod 的库。
- **有序分发**：默认保留注册顺序，配置优先级时同优先级按注册顺序；非零命中、零继续。回调异常记录有限诊断后继续，全部未命中返回零交回默认解析。
- **回调与路径都可定制**：可加载明确路径、复用已加载模块或委托平台目录/RID 解析。Mod 发现路径不自动成为原生库搜索路径，原生依赖目录由对应来源或宿主明确配置。
- **并发与递归**：以回调快照在内部注册锁外分发；回调的加载和缓存自行满足线程安全。避免在回调中对同一程序集、同一库名再次触发同一解析入口而无限递归。
- **生命周期**：注册返回的退订令牌由 Host/后端/Mod 作用域持有。避免静态集合强引用 collectible 程序集或长期持有 Mod delegate；使用不阻止程序集回收的安装记录，卸载前停止新请求并撤销其订阅。
- **退订边界**：退订仅撤销业务回调，不移除 CLR 已安装的统一入口，也不清除已绑定 P/Invoke 或强制切换其模块版本。正在执行的快照回调需与所有者释放过程协调。
- **句柄所有权**：缓存按导入程序集、来源和作用域等必要信息区分。复用宿主句柄与 SDK 自行加载句柄分别管理；仍存在导入调用、函数指针或原生回调时不提前释放原生模块。当前旧统一解析器本身没有句柄缓存，新版不能把该能力当作已经存在。
- **图形库一致性**：ImGui4net 及平台桥使用正确、相互兼容的同一原生实例和上下文；多回调机制不能使绑定误加载另一份不兼容图形库。

归属：Common 提供解析请求、分发与注册基础机制；平台/Unity 后端/第三方宿主提供各自加载回调；主项目通过资源作用域管理注册令牌。旧 `Install<T>()`、事件式入口可按兼容策略提供门面。

实施时验证单程序集多库、多回调回退与顺序、异常继续、重复安装、第三方注册冲突、搜索标志传递、并发注册/退订和 collectible ALC 回收。这是迁移要求，当前仅核对了旧实现并更新规划，尚未迁移解析器或安装 ImGui4net/OpenTK 依赖。
