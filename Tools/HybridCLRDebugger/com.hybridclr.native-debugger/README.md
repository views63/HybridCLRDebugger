# HybridCLR Native Debugger 0.1.0

仅本地开发，使用 Rider 内置 Attach to Unity Process。依赖 Unity 2022.3.62f3、已安装的 HybridCLR（基线 4feac30cb2，需 HybridCLR.Editor）及对应平台 IL2CPP 模块。Editor 包不包含引擎源码、调试库、游戏资源或签名；不要发布调试包或在非隔离网络监听。

## 安装和打包

1. 在 Package Manager 点 + → Add package from tarball，选择 tgz；或 Add package from disk 选择本目录 package.json。保留 Native~ 目录。先完成项目原有 HybridCLR 安装、代码生成和热更 DLL 编译，准备目标平台同批未混淆 DLL、Portable PDB 和可启动资源。不要把此工具当作热更新发布器。
2. 切换 Active Build Target，选择 IL2CPP。打开 Tools → HybridCLR → Native Debugger。填写 DLL/PDB folder（空值使用 HybridCLR 目标目录；程序集列表取自 HybridCLR，排除 preserved）。指定全新空目录，末级名如 HybridDebug-Local，不能复用普通导出或链接目录。
3. **启用**：确认 Local only, unobfuscated，勾选 Enable (one export)，按需勾选 Wait for debugger（启动即断点建议开启），点击 Export development project。使用 Build Settings 中启用的场景。已有干净的 Script Debugging 原生工程可先 Check compatibility，再 Apply / upgrade existing debug export；这不会改已有 boot.config 的等待设置。不要对同一份导出叠加旧 Python 补丁。
4. 导出成功不等于已生成 Player。原生编译及签名仍由项目完成：
   - Windows x64：VS 打开解决方案，编译 Release|x64（Unity 仍是 Development），确保 build/bin/x64/Release/HybridDebug 和 exe 一同部署，使用同次导出的数据和 GameAssembly.dll。
   - Android：仅 ARM64，禁用 minify，检查 unityLibrary/build.gradle 有 --enable-debugger。使用项目 Gradle 的 :launcher:assembleDebug，检查 APK 内 assets/HybridDebug、lib/arm64-v8a/libil2cpp.so 和调试签名，然后安装到测试设备。
   - iOS：使用源码形式的 UnityFramework，确认 Data/Raw/HybridDebug 在应用内；在 Mac 上用 Xcode 编译 ARM64、开发签名并安装至 iPhone。
5. Rider 打开对应版本源码，设置断点并附加目标 Player。先验证 AOT 再验证热更。只支持读取，不允许通过桥写变量或执行 getter。以实际加载 DLL 的 SHA256 定位 PDB；Assembly.Load(byte[], byte[]) 已传的符号优先。构建检查 CodeView GUID 和 Stamp；运行时版本不匹配不替换 DLL，也不会使用旧版符号。换版后更新同批符号并重新部署，移动端需重新封包签名。

## 脚本和关闭方式

自定义 Editor asmdef 引用 HybridCLR.NativeDebugger.Editor。调用方负责从真实渠道和混淆配置给出 localDevelopment 和 obfuscated，不要把交互选择当作渠道检测。启用时 options 必须含 Development，locationPathName 是独立导出目录，不是 exe 或 APK；原有 extraScriptingDefines 保留。

~~~csharp
var report = enableNativeDebug
    ? HybridDebug.DebugExport.Build(options, dllDirectory, wait, localDevelopment, obfuscated)
    : UnityEditor.BuildPipeline.BuildPlayer(options);
~~~

**禁用**：普通 BuildPipeline 不继承面板开关。使用全新无补丁目录及原有发布参数，确认无调试符号、桥和强制等待。已编译的二进制不会随取消勾选恢复。Restore owned source files 仅恢复清单管理的导出源码并移除新增文件；旁边的 .hybrid-debug 备份保留，原导出继续隔离。换版本先 Check，再 Apply；遇到未知源码、外部编辑、缺失备份或 pending.json，保留现场、改用全新路径重新导出，不要手删标记继续编译。卸载用 Package Manager 移除包及调用方引用。
