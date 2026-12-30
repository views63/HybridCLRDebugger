# HybridCLR Debugger — 优先验证 Unity 原生调试器

## P0–AndroidDemo 验收更新（2026-12-29）

**使用 Rider 自带 Attach to Unity Process，不安装模拟插件。** 通过的是带 NativeBridge 的独立开发包，不是裸 Unity、常规发布包或任意版本的 HybridCLR。以下记录优先于后文早期计划。

- Windows x64：SampleRoot.cs:145 作为 AOT 对照。用户确认 SampleEntry.cs:55 单步进入、跳出及 :145 重复命中。Rider 验收样本为 StepsWin64；后续 ScopeWin64 的作用域测试为协议探针验证。
- Android：用户已确认调试通过。10001 离线样本在 emulator-5554（x86_64 + ARM64 翻译）有协议记录：SampleEntry.cs:47 读到 objects.Length=1，:55 进入 RegisterDestroyListener:614 后返回 :56，:145 两次命中并正常分离。未把模拟器结果记为 ARM64 真机验收。
- 复验：从 Tools/HybridCLRDebugger 运行下列命令。需 .NET 11 SDK、PowerShell 7、Android SDK Build Tools 34.0.0。仅检查当前 Android 编译缓存、入包前 DLL、源码及 APK 内符号，不解包验证 YooAsset 内的 DLL，不代替运行时断点。

~~~powershell
./Check-Android.ps1 -Apk ./out/sample-build/SampleProject-10001-arm64-offline.apk
dotnet run --file Symbols.cs -- ./out/sample/ScopeWin64/DebugDLL ../../UnityProject
~~~

Android 使用 com.example.sampleproject.development，端口 56035。先设置断点，启动后在等待界面附加目标 Player，再放行。预加载约需 20 秒，不要提前强停。仅含 502 个 bundle，不验收完整业务。换 DLL 后重新核对配对符号，旧报告不能复用。仅在可信隔离网络使用；回退到干净导出，不把打过桥补丁的导出、调试 PDB 或等待配置带入发布流程。

### 仍需验证（不计为通过）

- P0：同场景比较未启用、启用未附加、附加无断点三态开销。
- P2/P3：晚附加、删除断点、暂停掉线重连、GC 压力、无客户端超时放行及正式包隔离。
- P4：复杂类型与只读限制；能读取参数不代表禁止求值和写入。
- AndroidDemo：ARM64 真机 USB、前后台切换、长暂停 ANR、断线恢复和调试端口暴露范围。P6 另行决策。


## P0 原生链路（无需独立插件）

在 Unity Hub 为 2022.3.62f3 安装 Windows Build Support (IL2CPP)，在主工程打开空闲 Editor，确认 unity-cli bridge 已连接。从本目录运行 PowerShell 7：

```powershell
./Check-Native.ps1
./Check-Native.ps1 -CheckPlayerTools
./Check-Native.ps1 -Compile
```

第一条核对实际工程、版本、后端、目标和开发版模块目录。第二条额外检查 VS 安装或开发者环境中的 x64 编译器和链接器，以及同版本 Windows SDK 头文件与库，不代替实际编译。第三条在 UnityProject/Temp 的唯一目录编译 Development 脚本，不经过 Obfuz。用 .NET 11 离线校验 SampleLogic 的 DLL、Portable PDB 和两份源码，成功后归档到 out/<批次>/StandaloneWindows64。符号检查器为独立的 Symbols.cs，不依赖 Adapter。超时先按 requestId 查询 eval-status，不要重复启动。脚本不切换平台、不修改项目设置，不生成或发布完整 Player。

真实验收另需独立 Windows64 IL2CPP Development Player，开启 Script Debugging、关闭 Obfuz，并核对实际加载 DLL 的哈希与 symbols.json。使用 Rider 自带 Attach to Unity Process 选择 Player，先命中普通 AOT 脚本，再对照 methods 中的 OnRefresh反复打开设置页验证 SamplePanel.OnRefresh。重启并在入口前等待连接，按 methods 中的 Entrance验证 SampleEntry.Entrance。记录停行、栈、继续与断开情况；符号检查成功不能替代这些验证。

### 原生验证记录（主仓 e2edbea7，Unity 2022.3.62f3）

补装 Windows IL2CPP 模块后已通过脚本编译。样本 MVID 为 271f9770-45d3-4e15-92d6-383f7653b66d，入口第 47 行对应 0x06000B60 / IL_0001，设置页第 96 行对应 0x06010C83 / IL_0001。重编后以新报告为准。普通脚本对照候选为 SampleRoot.Update 中的 GameTime.StartFrame()，首次停下后禁用该断点，避免逐帧中断。

本机原生源码中 vm-utils/Debugger.cpp 的 InitializeMethodToSequencePointMap 从 codeGenModule 读取 debuggerMetadata，而 hybridclr/metadata/InterpreterImage.cpp 将解释器 image 的 codeGenModule 初始化为空。需在实际调试包核实初始化时序、动态注册和命中路径，不能由此断定必然崩溃或必须改用插件。此为桥接前的观察，桥接后实测见顶部。

## 备选模拟探针（历史记录，Adapter 源码不在当前目录，以下插件命令不可直接运行）

从本目录用 PowerShell 7 运行 `./Build.ps1`（Windows x64、.NET SDK 11、Rider RD-263.9005.99；其他安装目录传 `-Rider`）。输出路径每次独立，ZIP 包含依赖 .NET 11 runtime 的模拟 Adapter，不包含 Player 或符号。

## Rider 验证

只在隔离实例测试。在新的 PowerShell 进程中将 `$env:RIDER_PROPERTIES` 指向临时 idea.properties（绝对路径），分别设置 idea.config.path、idea.system.path、idea.log.path、idea.plugins.path 为互不重叠的新目录，使用正斜杠。从该进程启动 rider64.exe，确认 idea.log 中四个路径均指向隔离目录，再从 Plugins → Install Plugin from Disk 安装 ZIP，重启沿用同一环境。测试后停止调试、卸载插件并关闭隔离实例。

在可丢弃的 C# 工程设置普通行断点，创建 Attach to HybridCLR (Mock) 配置并选择 Debug。预期仅模拟第一个断点，继续后等待断点变更或分离。模拟不解析 IL、源码根映射或条件；不可作为真实断点绑定证据。

## Windows64 符号

确认 Unity 2022.3.62f3 已安装 Windows Build Support (IL2CPP)，Standalone 后端 IL2CPP。在 UnityProject 的空闲 Editor 中通过 unity-cli 的 eval_csharp（statements）执行以下调用，输出目录须为项目内全新路径，不使用 ../：

```csharp
HybridCLR.Editor.Commands.CompileDllCommand.CompileDll("Temp/HybridProbe/StandaloneWindows64", UnityEditor.BuildTarget.StandaloneWindows64, true);
```

这只运行 Player 脚本编译，不经过 Obfuz。检查控制台编译错误及实际输出，不能只看 compile finish。关闭 Editor 前归档独立样本并运行：

```powershell
dotnet run --file Symbols.cs -- ../../UnityProject/Temp/HybridProbe/StandaloneWindows64 ../../UnityProject
```

输出仅验证给定文件配对与入口语句，不证明平台来源或实际加载模块。打包后仍需对最终文件复核。

## 2026-12-28 验证记录

- 主仓 e2edbea77550ee8041f8c54662fb26eba753553f，HybridCLR Unity 包锁 4feac30cb2e105992986c737f7f54992b8300e1a，原生仓 v8.11.0-0-g9aa15b3，未构建原生 Player。
- Rider RD-263.9005.99：intellij.rider、intellij.platform.dap；DebugAdapterSupportProvider 为 public、Experimental。声明 DotNetLineBreakpointType，使用 DapLaunchArgumentsProvider 发起 Attach。隔离 inspect 启动日志摘录：`Loaded custom plugins: HybridCLR Debugger (Mock) (sampleproject.hybridclr.probe, 0.1.0)`。只证明插件被识别，未验证交互式配置、断点转交及跳行。
- 独立 stdio 模拟客户端三次通过（行基准 1/0/1，中文及空格路径）。交互顺序：initialize → attach 请求 → initialized → 同文件两次 setBreakpoints → configurationDone → attach 响应 → stopped → threads → stackTrace → continue → continued → setBreakpoints([]) → disconnect → terminated。
- Windows64 Development 脚本编译失败：Unity.Collections CS7036、DOTweenPro CS0012。当前安装只发现 Mono 的 Windows Player variations，编译引用指向 Editor Data/Managed/UnityEngine。先补齐匹配版本的 IL2CPP 模块并重测，不改第三方源码。无 SampleLogic 符号映射、启动与性能基线；P0 未通过，不进入原生改造。
