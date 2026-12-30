# Unity 2022.3.62f3 / Windows x64 独立调试桥

### P4 增强版：Windows x64 实测边界

使用 out/sample/P4Win64/SamplePlayer.exe（项目原始热更 DLL，非测试程序集），Rider 选择 Attach to Unity Process。旧 ScopeWin64 没有本轮增强。新版桥需要从干净的匹配导出编译；旧版补丁会触发本地改动保护，不要强制覆盖。

- 实际项目协议探针：SampleEntry.cs:47 参数长度 1，单步到 51；55 进入 RegisterDestroyListener:614，跳出到 56；145 两次停在不同调用栈深度。
- 独立样本：对象字段、结构体、数组、List 的 _items、Dictionary 的 _entries、ref/out、同方法 int/string 实例、GC 后继续读取。集合通过字段和数组展开，非自定义集合视图。仅看原始字段，不执行属性或 ToString。
- 闭包与 Task.Yield、UniTask.Yield 恢复后的 MoveNext 中，$captured. 前缀表示状态机或闭包实际保存的字段；# 后缀区分编译器槽号。它不是原始词法作用域，也不重建跨 await 的逻辑栈。仅识别常见 Roslyn 命名；未保留在 PDB 或状态机中的值不能恢复。
- 隔离调试包对整个调试会话拒绝方法调用和变量写入（包括 AOT）。栈帧和对象字段、数组按请求最多 256 项，暂停期间最多 4096 个变量引用，引用链深度 8；超限、失效、越界请缩小请求或重新暂停。内联值类型字段不等同于引用层数。不要将此策略当作网络安全边界。
- 本轮为 Windows Player + Mono.Debugger.Soft 协议验证，未验 Rider 具体渲染、移动端、任意泛型共享形式或长时间压力。旧 Android APK 不含这些改动。验证记录在本机 out/sample/p4plus 的 real.txt、result.txt 和 edge.txt。

仅用于 SamplePlayer Development + Script Debugging 导出工程，需带 HybridCLR 和匹配的 Portable PDB。不要对 Unity 安装目录或生产包执行。已生成的 ScopeWin64 可以直接使用；不要在本次手工打过补丁的导出目录再执行安装。

新导出的同版本工程在 Tools/HybridCLRDebugger 下执行（先把 $player 指向新导出的解决方案目录）：

~~~powershell
python NativeBridge/apply.py $player --check
python NativeBridge/apply.py $player
Push-Location $player
try {
    msbuild SamplePlayer.sln /m:3 /p:Configuration=Release /p:Platform=x64 /p:WindowsTargetPlatformVersion=10.0.26100.0 /p:PlatformToolset=v145
} finally { Pop-Location }
~~~

脚本校验原始源码 SHA256，备份到导出目录 NativeBridge.original，重复应用应显示 Pending files: 0。仅在编译成功后将 build/bin/x64/Release/GameAssembly.dll 放入同次导出的调试包副本，不跨母包替换。回退直接启动未改动的 Win64。源码回退可重新导出，或核实无其他改动后从备份恢复对应文件至 Il2CppOutputProject/IL2CPP 并移除本补丁新增的 libil2cpp/vm-utils/HybridSymbols.inl。

现成包：先设 SampleEntry.Entrance 断点，启动 out/sample/ScopeWin64/SamplePlayer.exe，在 Rider Attach to Unity Process 选择该 Player。等待调试器时先附加再继续。仅修改热更代码时，关闭此 Player 和 UnityProject Editor 后执行：

~~~powershell
./Update-DebugDLL.ps1 -Player ./out/sample/ScopeWin64
~~~

原生桥在 Assembly.Load 注册文档、方法和序列点，通知已附加的调试器；带映射的方法禁用调用内联，按实际 IR 起始位置检查激活的序列点。会增加内存和运行时开销。以下为初版同步方法说明，增强版以顶部记录为准。每个活跃解释器帧持有独立上下文，返回及异常退栈时释放。跳出按解释器调用者的可执行点和原生线程、深度判断；AOT 保持原逻辑。局部变量仅映射 PDB 命名槽及有效类型，作用域交由调试器过滤。不要使用修改变量、表达式求值。未保证泛型实例、优化消除的 IL、异步逻辑栈、断线恢复或晚附加。

### Windows x64 回归（基线 e2edbea775，Unity 2022.3.62f3）

BridgeWin64 为已人工验证入口断点的旧包，保留作回退。StepsWin64 在独立导出工程以 Release x64 + --enable-debugger 构建，复用资源。自动回归临时关闭等待并在启动期间连接 Unity Mono.Debugger.Soft，结束恢复 wait-for-managed-debugger=1。人工使用时附加后若有 Debug (Player) 等待框请确认继续。

- SampleEntry.cs:47 参数 objects.Length=1；跳过至 51，54、55 命中，进入 RegisterDestroyListener:614，跳出到 56，栈深 8→9→8。
- 59 命中；145 两次命中，父帧分别为 Entrance:59 和 RegisterRuntimeModulesModules:87，之后分离。旧的跳出断言已在该路径回归。
- StepsWin64 已由用户在 Rider 验证第 55 行进入、跳出和第 145 行重复断点；该包未覆盖。ScopeWin64 为作用域修复版。ScopeFixture 是临时样本，不是业务包。
- 独立样本在真实 Player 上验证：单行循环同一 IL 7 命中三次，i=0/1/2；递归深度 9→12，跳出到 11；抛出异常后回到父帧 catch，最终 total=10；继续后旧栈帧被 InvalidStackFrameException 拒绝。
- Portable PDB 范围 [23,36) 的 scoped 在 IL 29 为 43。原版在 IL 36 仍可见；仅将热更局部变量结束位置转换为 Soft 的包含式上界后，IL 36 不再列出 scoped。词法块长度不变。此为可见性过滤，不是协议权限控制。
- 尚未验收：异常断连、长暂停及 GC 压力、ARM64 真机。模拟器不计为真机。

## iOS / Unity 2022.3.62f3（待 macOS 编译与签名真机验证）

只用于隔离的开发导出。不要在正式构建、App Store、Ad Hoc 或已有发布 Xcode 工程上运行；不要复用调试导出发布。保留正式工程，回退时改用干净导出。

1. Mac 安装匹配版本的 Unity iOS Build Support、Xcode、Python 3 和 .NET 11 SDK。使用同版 HybridCLR，并完成项目 iOS 的 AOT 和资源准备。确保未混淆的 SampleLogic、SampleProtocol 的 DLL 和 Portable PDB 位于 UnityProject/HybridCLRData/HotUpdateDlls/SampleOutput/iOS，DLL 同时与 UnityProject/Assets/SampleData/DLL 下的 .dll.bytes 一致。不要拿 Android 产物替代。只复用同平台、同版本资源。
2. 在 Unity Build Settings 选 iOS 真机 ARM64，启用 Development Build、Script Debugging、Wait For Managed Debugger，导出到全新 HybridDebug-iOS 目录。不要假定 build_ios.sh 的 Development 参数会打开脚本调试。确认 HybridCLR 已将 libil2cpp 源码复制到 Il2CppOutputProject/IL2CPP，且不再链接外部 libil2cpp.a。
3. 从 Tools/HybridCLRDebugger 执行以下命令，X 为上述导出绝对路径。首次检查应报告待写文件；第二次检查应为零。若原生源码版本、调试标志、DLL 或源码校验失败，核对输入，不跳过检查。

~~~sh
python3 NativeBridge/apply.py "$X" --ios --check &&
python3 NativeBridge/apply.py "$X" --ios &&
python3 NativeBridge/apply.py "$X" --ios --check
~~~

4. 用独立开发 Bundle ID 和 Apple Development 签名在 Xcode 构建。确认目标 .app/Data/Raw/HybridDebug 包含输出的两个 SHA256 文件名及对应 PDB；Data 放在 UnityFramework.bundle 的自定义工程不适用。仅用可信隔离网络，允许本地网络访问。启动等待时从 Rider Attach to Unity Process 选择 iPhone Player，附加后放行。原生层在 LoadAssemblyRaw 没收到符号时按实际 DLL 哈希查找；控制台 [HybridDebug] PDB read 只代表读到文件，No bundled PDB 表示该 DLL 未匹配，不能据此认定断点可用。
5. 记录设备、系统、Xcode、MVID 和控制台日志。依次验收 SampleRoot AOT、SampleEntry.cs:47 参数、:55 进入及跳出、:145 两次命中、继续与断开，再检查后台恢复、暂停断连和看门狗。以当前 PDB 行号为准。未做真机验证前不计为通过。

旧入口依赖 [独立包的版本化补丁](../com.hybridclr.native-debugger/Native~/2022.3.62f3/)，不要只复制 apply.py。新工程优先使用 [UPM](../com.hybridclr.native-debugger/README.md)。
