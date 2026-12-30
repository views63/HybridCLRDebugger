# HybridCLRDebugger 分阶段实施计划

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
- P4：Windows 独立包的变量读取、拒绝写入及拒绝方法调用已通过协议验证；Rider 展示和移动端仍待回归。
- AndroidDemo：ARM64 真机 USB、前后台切换、长暂停 ANR、断线恢复和调试端口暴露范围。P6 另行决策。


**状态：Windows 和 Android 独立开发包已验证核心断点，剩余验收见上。**首选 Rider 自带 Unity 支持，不要求另装插件。暂停独立插件和 DAP Adapter 开发，保留已有模拟探针。本文不授权修改公共契约或发布流程。

## 1. 先交付什么

在 Rider 的 `Attach to Unity Process` 中选择真实 Windows x64 IL2CPP 开发版 Player（不是 `Unity.exe` Editor），用原有 C# 行断点停在 `SampleEntry.Entrance` 的首个可执行语句，查看真实热更栈帧，继续后正常启动，再命中可重复触发的同步业务方法。**P3 完成这条链路才算 MVP。** 发现进程、成功连接、普通 AOT 断点命中均不能证明解释器可调试。

| 阶段 | 交付结果 | 前置条件 |
| --- | --- | --- |
| P0 | 原生附加对照、Windows64 符号样本、未改造 Player 实测与基线 | 无 |
| P1 | 定位原生调试链缺口，用最小探针验证热更停行、栈帧与恢复，作路线决策 | P0 对照和符号通过 |
| P2 | 落实选定路线，验证早期及晚附加、解释器暂停与恢复安全 | P1 通过，必要评审完成 |
| P3 | Rider 与真实 Windows Player 端到端验收 | P2 通过 |
| P4 | 同步单步、参数与基础局部变量只读查看 | P3 |
| AndroidDemo | Android 真机调试 | P4 |
| P6 | 按需评估异步增强、复杂对象、iOS 和版本扩展 | AndroidDemo 后按项立项 |

原插件路线估时不再适用。P0 后依据实际缺口估算 P1；P1 决策后重估至 MVP 的工作量。若原生已支持某项能力，直接复用并保留验证证据，不为满足阶段划分新增补丁。

**首版不做**：Unity Editor 调试替代、任意 AOT/C++ 源码单步、全进程冻结、跨 `await` 逻辑栈、表达式求值、修改变量、VS Code 前端、线上包远程调试。普通开发包和正式包均不默认启用调试器。

## 2. 已核对的工程事实

| 证据 | 对实现的约束 |
| --- | --- |
| Unity 版本（SampleProject：`UnityProject/ProjectSettings/ProjectVersion.txt`）、包锁（SampleProject：`UnityProject/Packages/packages-lock.json`）、HybridCLR 设置（SampleProject：`UnityProject/ProjectSettings/HybridCLRSettings.asset`） | 当前基线 Unity 2022.3.62f3，本机 HybridCLR 源码标签 v8.11.0。验证时分别记录 Unity 包锁、原生源码提交和实际构建版本。 |
| SampleSettings（SampleProject：`UnityProject/Assets/SampleFramework/Settings/SampleSettings.asset`）、SampleBuildCommand（SampleProject：`UnityProject/Assets/SampleFramework/Editor/HybridCLR/SampleBuildCommand.cs`） | 依次加载 SampleProtocol.dll、SampleLogic.dll。现有热更复制逻辑只复制 DLL，尚未证明目标平台最终 DLL 有可用的配套 Portable PDB。 |
| SamplePreload（SampleProject：`UnityProject/Assets/Scripts/Procedure/SamplePreload.cs`）、SampleLoadAssembly（SampleProject：`UnityProject/Assets/Scripts/Procedure/SampleLoadAssembly.cs`） | 两处均只传 DLL。预加载可能先于资源反序列化，后续直接复用已加载程序集。必须覆盖两条路径，不能重复加载补符号。 |
| SampleEntry（SampleProject：`UnityProject/Assets/Scripts/RuntimeModules/SampleLogic/SampleEntry.cs`） | `Entrance` 是一次性早期入口。不能等进入游戏后再附加并期望命中已经执行的代码。另选一个可重复触发的同步业务方法验收晚附加。 |
| 本机 Rider 2026.3.2，构建号 263.9005.99 | 已有 Unity 附加入口。此前[独立插件探针](../Tools/HybridCLRDebugger/README.md)仅验证隔离加载及独立模拟通信，不作为原生接入证据。 |
| Windows64 样本首次尝试 | Unity.Collections 报 CS7036、DOTweenPro 报 CS0012；当时仅发现 Windows Mono 变体。需复核 Windows Build Support (IL2CPP) 与编译引用，不能把缺模块认定为唯一根因。 |

HybridCLR 的 `metadata/PDBImage.cpp`、`transform/TransformContext.cpp`、`interpreter/Interpreter_Execute.cpp` 和 `InterpreterDefs.h` 是原生调查入口。已有栈行号映射不等于断点能力：当前执行 IP 和调用者返回地址语义不同，不能直接把堆栈打印时的偏移修正套到断点上。

## 3. 首选路线与切换条件

~~~text
Rider 自带 Unity 支持（Attach to Unity Process、C# 断点、调试窗口）
    ↕ Unity 现有脚本调试连接
Windows IL2CPP Player 内置调试器（先验证普通脚本）
    ↕ 待验证：动态程序集、序列点、暂停事件、栈帧与恢复
HybridCLR 解释器（IL → IR、执行位置、线程栈）
~~~

- 优先原样复用。若有缺口，先评估能否仅通过调试版运行时扩展补齐，保留 Rider 客户端和现有连接，不另开端口。不得假定内置调试器提供稳定扩展接口，或仅加载 PDB 就能绑定断点。
- 原生扩展以固定上游版本和可重放补丁维护在 `Tools/HybridCLRDebugger/`。不把 `UnityProject/HybridCLRData/` 或 `Library/PackageCache/` 当源码。版本不匹配即停止调试构建；原生改动需要重打母包。
- 业务逻辑留在 RuntimeModules。首次加载前处理符号或等待附加才允许最小启动桥接，说明加载时点与旧包影响。进入跨模块契约、架构边界或协议结构变更前，按 OpenSpec 流程（SampleProject：`docs/workflow.md`） 单独评审。
- **切换条件**：仅当对照和符号已通过，且实测与源码证明内置链路无法可靠表达必要的绑定、停行、栈帧或恢复，或改造风险不可接受时，提交复现、受限接口、替代成本和回退方案，经确认后才重启独立插件路线。构建失败、发现失败、错过一次性入口、符号不匹配都不是切换依据。若问题在解释器安全暂停，两条路线都必须先解决。

## 4. 分阶段执行与验收

### P0｜先验证未改造的 Unity 调试链

- [ ] 核实 Unity 版本、Windows IL2CPP 模块、Standalone 后端和实际构建日志。独立输出 Windows x64 IL2CPP 样本，开启 `Development Build` 和 `Script Debugging`，关闭 Obfuz，不改普通包默认值。记录无客户端启动结果、同场景帧耗时和解释器基准，固定机器、场景、构建参数和采样方法。
- [ ] 用 Rider 原生入口连接该 Player，记录进程、端点和版本。自动发现失败时用 `Add Player Address Manually` 区分发现与连接问题。选一个确认由 IL2CPP 编译、可重复触发的普通 C# 方法，验证断点、源码定位、调用栈和继续。
- [ ] 核对 Windows64 最终 SampleLogic DLL 哈希、MVID、调试目录、Portable PDB 标识和源码校验值，归档入口和可重复业务方法的可见序列点（源码行 → MethodDef token → IL offset）。禁止拿 Editor 的 `Library/ScriptAssemblies` 替代。
- [ ] 在同一连接中测试已加载 SampleLogic 的同步业务断点。再用 `Wait For Managed Debugger`（如可用）测试启动前预设入口断点，记录实际附加、模块加载、断点绑定及入口执行顺序。连接建立不等于断点配置完成；若无法控制时序，记录为待查，不判定原生不支持。

**通过条件**：归档真实 Player 构建参数、普通脚本命中及恢复证据、配对符号映射、性能基线和两种热更测试结果。热更未命中可进入 P1 定位；普通脚本或符号未通过则先修对应链路。

### P1｜验证原生调试器与解释器的接入点

- [ ] 以实际构建使用的 IL2CPP、HybridCLR 源码和运行日志对照普通脚本与热更方法。逐项追踪动态程序集与调试信息注册、待绑定断点重试时机、IL 到具体 IR 的映射、暂停通知、栈帧枚举、继续和分离。区分没有收到断点请求、未绑定、已绑定未执行及命中后无法展示。
- [ ] 仅针对确认的缺口做最小调试版探针。验证 Rider 不安装新插件即可在同步热更方法停行、显示正确源码与真实解释器调用链、继续并再次命中；暂停时分离应能恢复。记录线程暂停范围、GC 协调、锁与断连行为。不得用伪造 AOT 帧或仅打印行号代替。
- [ ] 输出决策：原生直接复用、原生加最小运行时扩展，或按第 3 节提交备选评审。缺少证据时保持待验证。

**通过条件**：原生路线需要真实热更命中、栈帧和恢复证据。若获准改走备选，先通过下述替代门槛，不能把模拟结果记为原生验证通过。

#### 备选门槛｜独立 Rider 插件 → stdio DAP Adapter → 本机调试 Agent

- [ ] 在隔离 Rider 验证内置 DAP API、现有 C# 行断点接收与源码跳转；不可用再评估 XDebugger。提供可安装 ZIP、构建及卸载说明，仅声明实测版本。
- [ ] 模拟初始化、附加、线程、调用栈、继续与分离。`initialized` 后同步断点，按协商能力发送 `configurationDone`，不等待可能延后的 `attach` 响应。覆盖中文与空格路径、行号基准、源码根映射、禁用、待绑定、拒绝及同文件全量替换。
- [ ] 干净实例连续三次附加与断开，确认停止能跳行，删除最后一个断点收到空列表，服务退出可重连。保存标注“模拟”的交互记录和界面证据。P2 仍须验证真实解释器，P3 改用独立入口完成同等真实验收。

### P2｜验证真实解释器的绑定与安全恢复

- [ ] 建立独立调试构建，保留最终 DLL 与 PDB 配对清单。两条加载入口共享首次加载策略，保持程序集顺序、预加载时机和去重逻辑。调试构建缺符号时明确报错，不用错误符号尝试绑定。
- [ ] 在首次方法转换前验证关闭解释器内联。以模块 MVID、方法 token、IL offset 标识断点，按具体方法实例绑定 IR。未转换方法延迟绑定，已转换方法支持晚附加。跳过隐藏序列点，对不可执行行给出实际绑定行或拒绝原因。
- [ ] 先以调试专用执行检查验证准确性，再根据基准决定是否增加专用 IR 指令。若改变 IR 布局，必须回归分支、循环、异常处理区间、泛型实例和返回位置。
- [ ] 原生路线用 Rider 预设断点并复用内置调试线程；仅备选路线另用控制台客户端验证 Agent。命中线程在安全点保存现场；通信线程独立处理继续与断开，不依赖 Unity `Update`，不持有元数据锁等待，不从通信线程调用 Unity 主线程 API。只暂停命中线程，明确其他线程仍会改变状态。
- [ ] 验证线程注册、GC 协调、暂停期间对象有效性及销毁顺序。分离、客户端异常退出或会话超时时唤醒暂停线程并清除断点。禁止跨恢复复用栈帧或对象引用。

**通过条件**：Windows Player 在首次转换前设置的断点和运行中新增的断点都能命中；当前源码位置与真实调用链一致。继续后正常进入游戏，循环再次命中；暂停时强制退出客户端、触发 GC 压力，均无挂死或崩溃。若暂停依赖主线程轮询或持锁等待，停止进入 P3。

### P3｜Rider × Windows 真实闭环（MVP）

- [ ] 在选定路线的符号绑定端（原生调试链或备选 Adapter）校验实际加载模块、DLL 哈希、PDB 标识和源码版本。符号不匹配时拒绝错误绑定并显示原因；模块变化时失效旧映射，禁止沿用原生地址。
- [ ] 优先验证 Unity 自带启动等待能否满足时序和超时要求；不满足时再评审最小桥接。调试包显式选择“启动等待附加”，在目标入口执行前有界等待断点配置完成；无客户端或超时则放行。正常启动路径不等待。已启动的 Player 支持附加到后续方法。
- [ ] 依次验收：Rider 预设入口断点 → 启动调试包 → 附加 → 真实停行 → 查看解释器调用栈 → 继续进入游戏 → 再次命中业务断点 → 分离。AOT 边界标为外部代码，不伪造帧。
- [ ] 反向验证错误 PDB、旧源码、删除断点、无客户端启动、暂停时断连、重新附加。对照 P0 测量关闭调试、未连接、已连接未命中三种状态，记录实际开销。

**通过条件**：另一名开发者仅凭附加说明、Rider 自带 Unity 支持、调试母包和匹配符号（仅备选路线另需插件 ZIP 和 Adapter）即可重复上述真实流程。普通开发包和正式包均无新增调试 Agent、调试监听端口、调试 PDB 或启动等待；现有启动和预加载正常。缺少任一真实验证，交付仍标为原型。

### P4｜同步单步和只读变量

Windows P4Win64 的项目与独立样本结果见[增强版记录](../Tools/HybridCLRDebugger/NativeBridge/README.md)。已验证循环、递归跳出、异常退栈、作用域、旧栈帧及对象句柄拒绝，以及闭包和异步恢复后保存的字段。复合项中尚未覆盖所有 AOT 边界及优化丢失变量的前端提示，不按全面通过计。

- [ ] 按可见序列点与线程、栈帧身份实现暂停、进入、跳过、跳出。覆盖同一行循环、递归、异常退出与 AOT 边界，不能仅按行号变化判断。
- [ ] 保存转换期的参数和局部变量实际布局，结合 PDB 作用域、局部签名及当前栈帧读取 `this`、参数、基础数值、枚举、字符串。只展示有效值；优化丢失或超出作用域的变量明确标为不可用。
- [x] 对象查看只读且限制展开深度与数量，不调用 Getter、`ToString()` 或任意业务方法。恢复执行后旧变量句柄立即失效。

**通过条件**：在固定输入的同步方法中逐步比对预期行号、栈深度和变量值；异常路径能退出，旧句柄被拒绝。异步方法可单独测命中，不将其计为跨 `await` 单步通过。

### AndroidDemo｜Android 真机

- [ ] 先验证 Rider 原生 Unity Android 发现与附加；仅在需要时按设备序列号建立本机 ADB 端口转发，记录本会话拥有的转发，结束时只清理自身资源。调试端点仅限回环地址，使用短期会话凭据，不将凭据或玩家数据写入日志。
- [ ] 在 ARM64 真机重复 P3/P4 核心流程，覆盖 USB 拔出、应用切后台、进程退出、重新连接和符号错配。单独验证预加载含 RuntimeModules 组件的资源，不改变加载顺序。
- [ ] 实测主线程暂停对 ANR、网络心跳和重连的影响；默认短暂停、超时自动恢复。使用离线场景或测试账号，不在真实玩家数据上验证。

**通过条件**：记录设备、系统、包版本、断点截图与恢复日志。无法可靠恢复或出现不可控 ANR 时不推广阻塞式真机调试，保留 Windows 版本并评估非阻塞快照。

### P6｜分别决策的增强项

| 能力 | 单独验收标准 |
| --- | --- |
| UniTask / async | 区分 `MoveNext` 物理帧与逻辑调用链；相同方法多个并发实例跨 `await` 不串步，取消和异常路径可退出。 |
| 结构体、泛型和集合 | 比对嵌套值类型、泛型实际布局、循环引用和大集合分页；不执行业务代码。 |
| iOS | 在 macOS 构建链和签名真机验证连接、暂停、看门狗与恢复；不从 Android 结果推断可用。 |
| Rider / HybridCLR 升级 | 每个新增支持组合重新跑插件加载、符号匹配、断点恢复和发布隔离；补丁不匹配时拒绝构建调试版。 |

## 5. 交付记录和回退

每阶段记录：源码提交、Unity/HybridCLR/Rider 版本、构建参数、样本标识、预期与实际结果、失败用例、未验证项和继续/暂停结论。验证日志去除凭据与个人路径。测试专用源码和本地样本不纳入 Git 提交。

- **IDE 侧**：停止原生附加会话；仅备选路线需关闭 Adapter、卸载独立插件；不得改写用户现有 Unity/.NET 调试配置。
- **Player 侧**：断开即恢复执行。调试母包、资源和符号使用独立输出与分发位置，不覆盖正常版本索引。要移除原生 Agent，切回未打补丁的母包与匹配资源，不能只替换热更新 DLL。
- **发布阻断项**：正式产物发现 Agent、端口、调试符号或启动等待，或预加载顺序发生回归，立即停止发布并恢复原构建链。

参考：[HybridCLR 加载程序集与符号](https://www.hybridclr.cn/docs/basic/runhotupdatecodes) · [解释器源码结构](https://www.hybridclr.cn/docs/basic/sourceinspect) · [DAP 规范](https://microsoft.github.io/debug-adapter-protocol/specification) · 仓库验证矩阵（SampleProject：`docs/verification.md`）。外部在线文档可能对应更新版本，版本行为以实际锁定源码和实测为准。

## P7 独立调试包实施记录

[UPM 使用方法](../Tools/HybridCLRDebugger/com.hybridclr.native-debugger/README.md) · [验收清单](../openspec/changes/extract-hybridclr-native-debugger/tasks.md)

- Unity 2022.3.62f3：UnityProject 临时嵌入包，最终脚本导入编译退出 0。移走验证副本后 manifest、packages-lock 与测试前 SHA256 一致。未改动业务加载器或默认发布入口。
- Windows：复用已有开发导出，MSBuild x64 增量原生编译成功。Mono.Debugger.Soft 回归 AOT Update:145、SampleEntry:47、55→614→56、145 两次。独立 Custom.dll 仅传字节，按散列找到符号，命中 Custom.cs:3，返回 33。P4 探针验证泛型、闭包、异步、集合和写入/调用拒绝。单独探针在启用等待时有超时；关闭等待后通过，尚未完成新版 Rider 手工等待回归。无图形运行存在 Facebook SDK Update 空引用，未验游戏业务。
- 三平台模拟源码布局：重复应用 0 写入，恢复源码逐字节一致。Windows 额外验证缺失/错配 PDB、符号集合变更、非法路径、外部编辑、未知源码、备份损坏和写入失败回滚。尚未跑一键导出全流程、各渠道及失败恢复矩阵。
- Android：JDK 编译 PdbReader、NDK ARM64 语法检查 Android.inl 通过；adb 无设备。iOS 缺 macOS/Xcode/真机。新版两平台均未完成编译、签名和设备断点验收，历史 APK 不作为证据。
