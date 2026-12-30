# HybridCLRDebugger

[安装与打包](Tools/HybridCLRDebugger/com.hybridclr.native-debugger/README.md) · [SampleProject 使用手册](docs/HybridCLRDebugger-Usage.md) · [实施记录](docs/HybridCLRDebugger.md) · [验收](openspec/changes/extract-hybridclr-native-debugger/tasks.md)

Unity 2022.3.62f3 + HybridCLR。独立维护的开发包是 Tools/HybridCLRDebugger/com.hybridclr.native-debugger。
使用 Unity Package Manager 从磁盘选择 package.json，或者在消费工程的 Packages 下建立指向包目录的目录联接。二者选一。切勿将整个仓库放入 Unity 的 Packages 目录。
默认不启用调试导出。包外的早期工具和文档用于 SampleProject，依赖原工程目录布局，不是 UPM 运行依赖。

## 本地开发

在本仓库修改、验证和提交调试器；消费工程只维护业务适配和本机引用。不要提交项目源码、原生导出、测试源码、密钥或机器配置。替换链接前关闭编辑器并确认旧目录是链接，不要递归删除目标目录。
