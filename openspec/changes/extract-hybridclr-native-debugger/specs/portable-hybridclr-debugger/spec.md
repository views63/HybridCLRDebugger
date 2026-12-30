# Spec Delta

## Purpose
让使用 HybridCLR 的 Unity 项目在不依赖特定游戏程序集、构建目录或资源框架的情况下，显式生成可供 Rider 附加的独立开发包，并保持普通构建与发布构建不受调试产物影响。

## ADDED Requirements

### Requirement: 独立安装与默认隔离
模块 SHALL 允许通过 Package Manager 安装且默认关闭，不依赖特定项目脚本、Python 或外部 .NET SDK。

#### Scenario: 普通构建
- **WHEN** 未请求调试或批处理仅存在编辑器本地开关
- **THEN** 不注入调试宏、补丁、PDB、等待选项或额外的运行时程序集

#### Scenario: 发布冲突
- **WHEN** 正式渠道请求调试或普通构建指向已打补丁的输出
- **THEN** 在产生可分发包前终止并说明原因

### Requirement: 可移植符号匹配
模块 SHALL 只为当前加载的热更 DLL 提供身份匹配的调试符号，不要求业务代码替换加载接口。

#### Scenario: 自定义程序集
- **WHEN** 项目使用自定义程序集名称且提供同批 DLL 和 Portable PDB
- **THEN** 在支持的调试 Player 中可以用原生 Rider 附加并命中对应源码

#### Scenario: 版本不同
- **WHEN** 构建时发现错配或运行时加载另一版本 DLL
- **THEN** 构建时拒绝错配，运行时不绑定错误符号且不阻断原加载路径

### Requirement: 安装与恢复
模块 SHALL 支持只读检查、幂等应用、已知版本升级和受保护的恢复。

#### Scenario: 重复应用和恢复
- **WHEN** 相同补丁重复应用后执行恢复
- **THEN** 第二次应用不写文件，恢复后原始文件逐字节一致且模块新增文件已移除

#### Scenario: 本地修改或部分失败
- **WHEN** 源码不匹配、备份损坏、用户修改或写入中断
- **THEN** 不覆盖用户变化，不继续编译混合状态，报告冲突和恢复步骤

### Requirement: 三平台构建接入
模块 SHALL 支持独立 Windows x64、Android ARM64、iOS ARM64 原生开发导出，明确区分导出、编译、签名和设备验证状态。

#### Scenario: 开发构建
- **WHEN** 在兼容环境显式请求调试构建并选择等待
- **THEN** 在原生编译前完成符号和补丁接入，目标 Player 可等待附加，并保留 P4 只读限制

#### Scenario: 缺少工具链
- **WHEN** 目标平台编译环境不可用
- **THEN** 明确列出缺失条件，不报告调试包已构建或设备已验收
