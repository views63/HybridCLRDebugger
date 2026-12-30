# HybridCLR 调试使用手册

适用：SampleProject / Unity 2022.3.62f3 / IL2CPP / HybridCLR。使用 Rider 内置 Unity 支持，**无需安装额外插件**。目标是独立 Player，不是 Editor。普通 Development 包不一定含解释器调试桥。

## 独立 UPM 路径（P7）

[安装、按次开关、脚本调用和回滚](../Tools/HybridCLRDebugger/com.hybridclr.native-debugger/README.md)。默认关闭，安装后在 Tools → HybridCLR → Native Debugger 显式导出；未替换 SampleBuildTools。导出后仍需原生编译。以下旧入口仅用于原样本，不要与 UPM 叠加。

## 打包时如何启用和禁用

**当前没有统一的 HybridCLR 调试开关。** 先选包类型。Unity 的 Development Build 只表示开发包，Script Debugging 负责脚本调试连接；要命中解释器里的热更代码，还要编译原生桥，并在加载 DLL 时提供同批 Portable PDB。只勾 Development Build、只放 PDB 或只定义宏都不够。

| 打包配置 | 热更断点调试包 | 普通开发包（不调热更） | 正式发布包 |
| --- | --- | --- | --- |
| Development Build | 开 | 开 | 关 |
| Script Debugging | 开 | 仅需 AOT 调试时开 | 关 |
| Wait For Managed Debugger | 调启动入口时开；当前 iOS 工具要求开 | 默认关 | 关 |
| SAMPLE_LOCAL_DEBUG_DLL | 仅 Windows 外置 DLL 方案开 | 不定义 | 不定义 |
| NativeBridge 补丁及热更调试符号 | 使用独立导出，按平台接入 | 不应用、不随包分发 | 干净导出，不应用、不随包分发 |
| 热更代码混淆 | 关，保留源码与 PDB 的对应关系 | 按开发配置 | 恢复项目发布策略 |

### 启用：在第一次构建 Player 前完成配置

1. 在 Unity 中打开 **File → Build Settings**，切换到目标平台，确认使用 IL2CPP。按上表依次勾选开发包、脚本调试和启动等待。使用项目脚本打包时，检查实际传给 BuildPipeline.BuildPlayer 的 BuildPlayerOptions.options：对应 BuildOptions.Development、BuildOptions.AllowDebugging、BuildOptions.WaitForPlayerConnection。脚本显式设置选项时，不要假定界面勾选会自动生效。这里是 Unity API 名称，不是 BuildCLI 命令行参数。
2. 使用目标平台未混淆的 SampleLogic、SampleProtocol DLL 和同批 PDB。只对本次独立调试导出启用以下配置，不把宏或补丁写入共享发布配置。
   - **Windows x64**：通过本次构建的 BuildPlayerOptions.extraScriptingDefines 追加 SAMPLE_LOCAL_DEBUG_DLL，保留原有宏；若用界面构建，可在 Player Settings → Other Settings → Scripting Define Symbols 的 Standalone 组临时添加，构建后恢复。导出 Visual Studio 工程，按第 5 节应用原生桥并编译。将完整 DebugDLL 放在 SamplePlayer.exe 同级。这个宏只控制 Windows 本地 DLL 加载，不是全平台调试开关。
   - **Android**：不用 Windows 宏。先确认独立调试构建的预加载和常规加载路径都能将匹配 PDB 交给 Assembly.Load，再导出 Gradle 工程，应用 NativeBridge/apply.py 的 --android 补丁，编译并签名。**当前分支没有保留 10001 样本的临时 Android 符号加载实现**；普通 Android 打包仅打开上述勾选项并打原生补丁仍不够。直接验证请使用第 3 节现成离线包。
   - **iOS**：不用 Windows 宏。按第 5 节导出独立 HybridDebug-iOS 工程，在 Xcode 编译签名前运行 --ios 检查、应用和复查。当前仅工具适配，真机待验。
3. 安装或启动后按第 1 节验证。能附加或命中 SampleRoot 只说明 AOT 链路可用；以 SampleEntry 热更断点命中为准。

### 禁用：恢复普通构建或正式发布

1. 在实际生效的打包配置中移除调试专用宏和等待选项。正式包还要关闭 Script Debugging 和 Development Build；脚本构建同步移除表中对应的 BuildOptions 标志。恢复原有混淆、签名和资源策略。
2. **使用未打补丁的干净导出目录重新构建 Player**，不执行 NativeBridge/apply.py，不复用已打补丁的 GameAssembly.dll、libil2cpp.so 或 Xcode 工程。移除调试专用符号加载步骤，不把 DebugDLL、assets/HybridDebug/*.pdb、Data/Raw/HybridDebug 或调试备份打入发布包。正常业务 DLL、AOT 元数据和独立归档的崩溃符号仍按原流程保留。
3. 发布前检查最终包而非只看 Unity 面板：确认无上述调试目录、无启动等待、未开启脚本调试，并在不连接 Rider 时验证热更启动。**取消等待、断开 Rider 或删除 PDB 都不等于禁用调试桥。** 切换构建开关需要重新构建受影响的 Player，不要求无条件全量重打资源。

| 手头有什么 | 从哪里开始 |
| --- | --- |
| 本机已有 Windows 调试目录 | 第 1、2 节 |
| 已有 Android 离线 APK | 第 1、3 节 |
| 只改了热更 C# | 第 4 节 |
| 新机器、从零构建或 iOS | 第 5 节 |

本机示例路径以 C:\ExampleWorkspace 为根。所有 PowerShell 示例在 PowerShell 7 中执行。先运行：

~~~powershell
Set-Location C:\ExampleWorkspace\Tools\HybridCLRDebugger
$win = './out/sample/P4Win64'
$apk = './out/sample-build/SampleProject-10001-arm64-offline.apk'
~~~

out 为本机产物，不随 Git 分支分发。目录不存在时先获取对应调试包及源码版本；不要拿普通包或其他平台的符号替代。

## 1. 在 Rider 上验证断点

1. 用 Rider 打开 UnityProject 对应的解决方案。确认断点未静音，在 [SampleEntry.cs](../UnityProject/Assets/Scripts/RuntimeModules/SampleLogic/SampleEntry.cs) 设置下表中的断点。
2. 按第 2 或第 3 节启动 Player。若显示等待调试器，先保持等待。
3. 在 Rider 搜索并执行 **Attach to Unity Process**，选择目标设备上的 SamplePlayer Player，核对设备和进程，避免选中 Unity Editor 或另一台 Player。连接成功后再放行等待界面。若错过入口，重新启动并提前附加。
4. 每次停下后查看调用栈和变量，用 Resume 继续。结束时使用 Detach 断开。

| 样本位置 | 操作与预期 |
| --- | --- |
| SampleRoot.cs:145 | 可选的 AOT 对照。命中一次后禁用，避免每帧中断。仅此处命中不代表热更调试成功。 |
| SampleEntry.cs:47 | 在 Entrance 查看 objects；Android 样本中 Length 为 1。 |
| SampleEntry.cs:55 | Step Into 进入 RegisterDestroyListener，Step Out 回到调用方，样本下一行为 56。 |
| SampleEntry.cs:145 | 在 RegisterSampleModule 继续执行，样本启动过程中可停两次。检查两次调用栈。 |

行号仅对应验证样本。代码变更后按方法名和符号报告中的 points.line 选择可执行行，不要在空行、注释或已执行过的入口等待。

## 2. Windows x64：启动现成 Player

P4Win64 为本次只读变量增强版。Rider 中展开原始字段查看集合及嵌套对象，闭包和异步状态机的保存值显示为 $captured. 前缀；不要启用自动属性求值。详见[支持边界](../Tools/HybridCLRDebugger/NativeBridge/README.md)。

保留整个 Player 目录（包括 Data、原生库及 DebugDLL），不要只复制 exe。以下命令使用 .NET 11 SDK 核验调试 DLL、Portable PDB 和源码，成功后启动：

~~~powershell
dotnet run --file Symbols.cs -- "$win/DebugDLL" ../../UnityProject
if ($LASTEXITCODE -ne 0) { throw '符号不匹配，停止启动' }
$exe = Get-Item "$win/SamplePlayer.exe"
Start-Process -FilePath $exe.FullName -WorkingDirectory $exe.DirectoryName
~~~

按第 1 节附加。StepsWin64 是先前 Rider 验证样本，ScopeWin64 包含后续作用域修复；不要在两者间混搭 DLL 和 PDB。

## 3. Android：安装离线调试包

在本机启用 USB 调试并授权设备。安装前确认目标是测试设备，已存在同包名时先确认可以覆盖安装。以下示例使用已验证模拟器；真机请改为 adb devices 列出的序列号。

~~~powershell
./Check-Android.ps1 -Apk $apk
if (!$?) { throw '请核对 APK 和本机编译缓存' }
$adb = 'C:/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb.exe'
& $adb devices
$serial = 'emulator-5554'
& $adb -s $serial install -r $apk
~~~

确认安装输出 Success，再从设备启动应用，按第 1 节附加。已装同一版本可跳过安装。包名 com.example.sampleproject.development，托管调试端口 56035。等待放行后首次预加载约需 20 秒，不要立即强停。

- 使用 **offline.apk**，不是依赖开发服的 lite.apk。精简包只含 502 个资源包，适合启动和断点验证，不用于验收完整业务。
- Check-Android.ps1 依赖 .NET 11、Android SDK Build Tools 34.0.0、同批次 SampleOutput/Android 和入包前 DLL 缓存。只有 APK 时可直接安装验证，但不能声称已完成离线符号校验。该脚本不解包核验 YooAsset 内实际运行的 DLL。
- 已记录的是 x86_64 模拟器通过 ARM64 翻译运行的结果，不代替 ARM64 真机验收。

## 4. 修改代码后，是否需要重新构建？

| 改动 | 最小更新范围 |
| --- | --- |
| 只调整断点、重新附加 | 不构建。启动入口已执行时重启 Player。 |
| Windows 仅改兼容的热更逻辑 | 退出 Player，备份 DebugDLL，关闭本工程 Editor 后执行下方脚本，再核验并重启。 |
| Android 或 iOS 改热更逻辑 | 使用对应平台重新编译的 DLL 和同批 PDB，同步含 DLL 的资源与包内符号，重新打包签名。未变的同平台资源可复用。Windows 更新脚本不适用。 |
| AOT 入口、原生桥、裁剪、泛型桥接或调试编译选项改变 | 重新生成受影响的 AOT/原生代码并构建 Player；仅替换热更 DLL 不够。 |

Windows 更新前先查看参数，显式指定目标 Player，防止写入其他样本：

~~~powershell
Get-Command ./Update-DebugDLL.ps1 -Syntax
./Update-DebugDLL.ps1 -Player (Resolve-Path $win).Path
~~~

更新后重复第 2 节。若失败，保留错误输出，恢复整套匹配的 DebugDLL，不要只回退单个 PDB。

## 5. 新导出和 iOS

- Windows：按[原生桥说明](../Tools/HybridCLRDebugger/NativeBridge/README.md)准备独立 Development + Script Debugging 导出。需要外置 DebugDLL 时编译启用 SAMPLE_LOCAL_DEBUG_DLL。先执行补丁检查，再应用并编译，不能给现成 exe 直接打源码补丁。
- Android：现有 --android 入口限定本机独立 AndroidDemo Gradle 导出及包名。补丁本身不负责生成精简资源、附加 PDB 加载代码或签名。仓库不包含从空目录一键还原 10001 离线 APK 的完整流水线。
- iOS：**已完成工具适配，未通过 Xcode 编译及签名真机验收**。在 Mac 上按[原生桥说明中的 iOS 章节](../Tools/HybridCLRDebugger/NativeBridge/README.md)准备 HybridDebug-iOS 导出、同批 iOS 符号和开发签名，再执行 --ios 检查、应用、复查。真机需另验暂停、前后台、断线恢复和看门狗。

## 6. 断点未命中时按顺序排查

1. 找不到 Player：确认是 Script Debugging 开发包、进程仍存活、网络可信且可达，Android 再核对设备授权和序列号。
2. AOT 也不停：核对附加目标、断点静音和执行时机；启动失败先看 Player.log 或目标设备日志。
3. 只有 AOT 停：确认实际包已编译原生桥，热更程序集已加载且符号与运行时 DLL 一致。不要仅凭 Rider 已连接或本地 PDB 存在判定成功。
4. 入口不停但后续能停：先排除附加过晚；重新启动，等待附加后再放行。
5. 仍失败：记录源码提交、平台、包名、MVID、断点行、调用栈及加载日志。不要优先全量重打资源。

仅在可信隔离网络使用。严禁将打过补丁的导出、调试符号、等待配置或本地 DebugDLL 用于正式发布。回退使用干净导出。更多验证范围见[实施计划](HybridCLRDebugger.md)。
