# Design

## Context
基线 sample-revision，Unity 2022.3.62f3，HybridCLR 4feac30cb2。现有 SampleBuildTools 显式组装 BuildPlayerOptions；仅依赖 Unity 面板无法保证脚本构建生效。已验证的旧 Android APK 不能代表新版模块。UnityProject/Packages 清单已有工作区修改，安装时不得覆盖。

## Goals / Non-Goals
目标是独立包、显式选择、按实际程序集匹配和可恢复的独立输出。不修改 Unity 安装目录、全局 HybridCLR 共享目录或业务加载器，不提供新 IDE 插件，不改变发布流水线的签名、上传及业务资源生成策略。

## Decisions
1. 在 Tools/HybridCLRDebugger 下建立 com.hybridclr.native-debugger；Editor asmdef 仅包含编辑器代码。版本化补丁资源为唯一真相源，放到 UPM 可分发但 Unity 不编译的目录；原工具改读该来源，保留旧命令入口，不复制维护两套 P4。运行时只改独立导出，包内不携带 Unity 原生源码、项目 DLL、调试库或签名材料。
2. Tools/HybridCLR/Native Debugger 面板提供开关、等待、目标、程序集来源、兼容检查和恢复。配置按项目隔离，批处理构建不得继承交互开关。构建适配器在 BuildPipeline.BuildPlayer 前审核实际选项，显式请求只允许 Development + IL2CPP 独立导出，追加 AllowDebugging 和可选 WaitForPlayerConnection，不覆盖调用者宏。正式渠道、混淆、非导出模式与启用请求冲突则失败，不静默降级。禁用时不改变原选项。
3. Editor C# 从 HybridCLR 配置取得程序集列表，支持显式目录；按目标收集 DLL 和 Portable PDB，校验 PE CodeView GUID、Stamp 与 PDB ID。按 DLL SHA256 编址。优先保留调用方已提供的符号；缺失时在 LoadAssemblyRaw 查找。Windows 使用应用相对路径，Android 通过平台资产读取接口支持压缩 APK，iOS 使用签名应用数据目录。未匹配不加载其他符号，不改变正常 DLL 加载结果。构建时缺少请求程序集或错配必须在写入前报错。
4. 安装器校验版本、所有文件摘要、路径边界和独立输出身份；校验通过才建立导出外备份与事务清单，记录原始、已安装及新增文件摘要。重复安装无写入；升级从已核验原版重新计算，不叠加补丁。异常逆序恢复本次写入；备份损坏、软链接越界、外部编辑或未知历史状态拒绝覆盖。清理只涉及本次拥有且内容匹配的文件。旧无清单导出改用全新路径。
5. 生命周期：构建前预检 → 导出并等 HybridCLR 复制完成 → 编译前补丁与符号入包 → 原生编译 → 检查实际产物及报告 → finally 释放本次状态。Windows 以新导出解决方案为边界；Android 在 Gradle 编译前处理 unityLibrary；iOS 在 HybridCLR 后处理之后且 Xcode 编译之前处理。缺少工具链时显式报告未完成，不把导出当作编译成功。普通构建拒绝复用被标记输出，原生缓存按模式隔离。
6. 迁移与回滚：先保留旧 Windows 验证样本对照；通过工具和 Unity 验证后再替换本项目调试入口。关闭开关，恢复校验通过的导出或使用独立干净导出，移除包和可选适配器，核验无符号目录、调试桥标记和强制等待。无需回退玩家数据、重生成协议或全量资源。

## Risks / Trade-offs
精确版本白名单降低通用性，但比猜测源码布局可靠。Android JNI 生命周期、iOS 数据目录、构建回调顺序和旧缓存需实测。只读调试不提供网络鉴权，仅允许隔离测试网络。外部分发前复核补丁及第三方许可。允许记录构建摘要，不记录源码内容、凭据或玩家数据。
