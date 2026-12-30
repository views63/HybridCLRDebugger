# Proposal

## Why
当前原生桥已能在独立 Windows Player 上调试热更代码，但安装器依赖固定工程目录、包名和程序集，Android 的历史样本还依赖临时加载逻辑。直接移植会要求修改业务代码，重复导出还可能把调试库带入正式包。

## What Changes
- P7.1–P7.2：提供独立 Unity UPM 包、项目级面板及单次构建开关，保持 Rider 原生协议。
- P7.3：根据 HybridCLR 配置收集同批符号，在三平台按实际 DLL 内容查找，无需业务层替换 Assembly.Load。
- P7.4：针对已验证源码集提供检查、安装、升级、恢复和冲突保护。
- P7.5：为 Windows x64、Android ARM64、iOS ARM64 的独立开发导出接入原生编译前处理，正式产物隔离并检查残留。

## Capabilities

### New Capabilities
- `portable-hybridclr-debugger`: 跨项目安装、按次启用、符号配对与可恢复的开发构建。

### Modified Capabilities
无。

## Impact
涉及 Tools/HybridCLRDebugger 的补丁来源与工具兼容、独立包、Unity 构建入口和使用文档。不改变资源格式、版本索引、协议、业务程序集加载顺序、签名分发或默认发布选项。需要目标工程 Unity 导入、平台工具链和移动设备验证。P7.6 独立消费工程验收另行安排。
