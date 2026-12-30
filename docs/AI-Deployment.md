# AI 部署指南：将 HybridCLR Native Debugger 接入新 Unity 工程

适用包：`com.hybridclr.native-debugger`。这是本地开发用 Editor 包，不是 Rider 插件。**默认只安装并验证 Unity 编译**，不改业务加载器，不做全量资源构建，不安装到设备，不提交或推送。已有 HybridCLR 的项目不需要复制原示例工程。

## 直接发给 AI

```text
请读取调试器仓库 docs/AI-Deployment.md，按文档实际操作，不只给方案。
调试器仓库：<克隆后的绝对路径>
目标 Unity 工程：<直接包含 Assets、Packages 和 ProjectSettings 的绝对路径>
范围：安装并验证编译
保留现有更改。已有相同引用则复用；版本不兼容、引用冲突或目标不明确时停止并报告。
输出实际路径、变更文件、验证证据、未验项和撤销办法。
```

可将范围改为“再导出 Windows x64 / Android ARM64 / iOS ARM64 开发工程”，并补充目标平台、DLL/PDB 目录、全新输出路径、是否等待调试器。原生编译、签名、设备安装和断点回归分别说明授权范围。只缺非必填参数时使用文档默认值。

## 1. 只读预检

1. 读取两边适用的仓库规则，分别核对 Git 根目录、分支、状态。记录目标工程的包清单、锁文件、已有链接及其指向；保存改前字节副本到工程外的独立临时目录。工程可能位于 Git 仓库子目录，不以当前窗口或进程名猜路径。
2. 核对 `ProjectSettings/ProjectVersion.txt`。当前导出器精确要求 **2022.3.62f3**，不是所有 2022.3。确认已安装并启用 HybridCLR，能编译 `HybridCLR.Editor`，已知基线为 `4feac30cb2`。若未安装，先报告前置缺口，不自动升级 Unity、替换 HybridCLR 或修改全局 IL2CPP。最终兼容性还取决于原生源码摘要。
3. 检查 [包清单](../Tools/HybridCLRDebugger/com.hybridclr.native-debugger/package.json) 的 Mono.Cecil、Newtonsoft.Json 依赖可解析。已有依赖冲突不强制降级。检查 manifest、packages-lock、Packages 子目录、Assets 及已有 asmdef 是否有同名包或程序集；冲突时不叠加安装。
4. 目标 Editor 正在运行时不要并发启动第二个实例。先让用户保存并关闭，或在确认目标实例后通过 Package Manager 接入并在原实例验证。不要强制退出。仅在可信本地项目执行 Unity 导入。

## 2. 安装：只选一种方式

### Windows 默认：本地目录联接

在 PowerShell 7 中替换前两行。将下列代码块在同一个会话执行。此方式不手写 manifest；Unity 可能更新 packages-lock.json。只链接包目录，不能链接整个仓库。两个根目录应独立，不能循环引用。

```powershell
$Repo = 'C:\Tools\HybridCLRDebugger'
$Project = 'C:\ExampleWorkspace\UnityProject'
$ErrorActionPreference = 'Stop'
$Repo = (Resolve-Path -LiteralPath $Repo).Path
$Project = (Resolve-Path -LiteralPath $Project).Path
$Name = 'com.hybridclr.native-debugger'
$Package = Join-Path $Repo "Tools/HybridCLRDebugger/$Name"
$Packages = Join-Path $Project 'Packages'
$Link = Join-Path $Packages $Name
$Version = '2022.3.62f3'
if (!(Test-Path -LiteralPath "$Project/Assets" -PathType Container) -or
    !(Select-String -LiteralPath "$Project/ProjectSettings/ProjectVersion.txt" -Pattern '^m_EditorVersion:\s*2022\.3\.62f3\s*$' -Quiet)) { throw 'Wrong Unity project or version' }
if ((Get-Content -LiteralPath "$Package/package.json" -Raw | ConvertFrom-Json).name -ne $Name) { throw 'Wrong package' }
foreach ($file in 'edits.json','android.json','HybridSymbols.inl','Windows.inl','Android.inl','IosSymbols.inl','PdbReader.java') {
    if (!(Test-Path -LiteralPath "$Package/Native~/$Version/$file" -PathType Leaf)) { throw "Missing $file" }
}
$manifest = Get-Content -LiteralPath "$Packages/manifest.json" -Raw | ConvertFrom-Json
if ($manifest.dependencies.PSObject.Properties.Name -contains $Name) { throw 'Inspect existing manifest reference; do not add a junction' }
$existing = Get-ChildItem -LiteralPath $Packages -Force | Where-Object Name -eq $Name
$Created = $false
if ($existing) {
    if ($existing.LinkType -ne 'Junction' -or $existing.Target -ne $Package) { throw 'Existing package or different link' }
} else {
    New-Item -ItemType Junction -Path $Link -Target $Package | Out-Null
    $Created = $true
}
Get-Item -LiteralPath $Link | Select-Object FullName,LinkType,Target
```

确认目标准确，并用 `git status --short` 复查。若 Git 枚举出联接内源码，经项目规则允许，可在消费仓库本地 `.git/info/exclude` 添加相对于 Git 根目录的精确目录规则，例如 `/UnityProject/Packages/com.hybridclr.native-debugger/`。不忽略整个 Packages 或锁文件，不提交链接或包副本。

### macOS / 不支持联接的环境

通过 Unity Package Manager → **Add package from disk** 选择上述包目录的 package.json；已有相同磁盘引用则跳过。无 GUI 时，可在目标项目允许修改清单的前提下，仅向 manifest.json 的 dependencies 添加同名项，值为指向包目录的本地 UPM 路径，例如 `file:../../HybridCLRDebugger/Tools/HybridCLRDebugger/com.hybridclr.native-debugger`。相对路径从目标 **Packages 目录** 计算，先解析并比对真实路径，不照抄示例。保留其他依赖、编码和格式，不能把本机绝对路径提交给团队。

## 3. 验证安装

目标 Editor 已关闭时，在 Windows 复用上面的变量执行。其他系统使用同版本 Unity 的实际可执行文件和相同参数；已有项目验证入口优先。不要启动 Player 构建。

```powershell
$Unity = "C:\Program Files\Unity\Hub\Editor\$Version\Editor\Unity.exe"
$Log = Join-Path ([IO.Path]::GetTempPath()) "HybridDebug-$([guid]::NewGuid()).log"
if (!(Test-Path -LiteralPath $Unity -PathType Leaf)) { throw 'Locate matching Unity Editor' }
$ArgsLine = '-batchmode -nographics -quit -projectPath "{0}" -logFile "{1}"' -f $Project,$Log
$p = Start-Process -FilePath $Unity -ArgumentList $ArgsLine -WindowStyle Hidden -PassThru -Wait
"exit=$($p.ExitCode) log=$Log"
if ($p.ExitCode -ne 0 -or (Select-String -LiteralPath $Log -Pattern 'error CS\d+|Scripts have compiler errors|Failed to resolve packages' -Quiet)) { throw "Inspect $Log" }
if (!(Test-Path -LiteralPath "$Project/Library/ScriptAssemblies/HybridCLR.NativeDebugger.Editor.dll")) { throw 'Editor assembly missing' }
```

验收必须同时核对：Unity 解析的是目标包路径（日志、Package Manager 或 PackageInfo），无编译错误，Editor 程序集存在。不能只凭旧 DLL 或退出码。交互模式再确认菜单 **Tools → HybridCLR → Native Debugger**，默认不开启。比较目标仓库及包仓库前后差异，报告锁文件变更。若只授权安装，到此停止。

## 4. 可选：独立开发导出和调试

- 先确认是明确授权的本地、未混淆、非发布开发包，Active Build Target 与目标一致，后端 IL2CPP，平台模块齐全。使用项目自身的 HybridCLR 生成流程及实际启用场景。优先复用可启动资源，只重编需要更新的 DLL 和同批 Portable PDB。不要套用旧工程的程序集名、宏、渠道或 Python 补丁。
- 面板填写 DLL/PDB folder（留空取 HybridCLR 目标目录）和新空目录 `HybridDebug-<本次标识>`。勾选 Local only, unobfuscated、Enable (one export)，按需选择 Wait for debugger，然后 Export development project。**Check compatibility 针对已有原生导出，不是安装检查**。
- 自动化时复用目标项目已有的 Editor 构建入口，参考[调用示例与平台步骤](../Tools/HybridCLRDebugger/com.hybridclr.native-debugger/README.md)。`HybridDebug.DebugExport.Build` 接收参数，不可直接当作无参 `-executeMethod`。没有合适入口且未授权新增代码时，交付面板操作说明，不声称已导出。
- Windows 编译同一导出的 VS 解决方案 Release|x64；Android 只选 ARM64、禁用 minify，构建 Gradle debug APK；iOS 必须用 Mac、Xcode 和开发签名。不要复用普通发布输出或跨导出替换原生库。原生编译、签名和设备结果分别记录。
- Rider 使用内置 Attach to Unity Process。在新工程里找必经 AOT 语句及确实被加载的热更方法，分别验证断点、单步进入/跳出、重复命中与变量只读。只命中 AOT 不算成功。若热更断点未命中，检查目标进程、实际 DLL 的 SHA256、同名散列 PDB、源码版本和加载器是否已经传了另一份符号。未接设备或未实际附加就写“未验证”。

## 5. 冲突与回滚

缺少 PDB、摘要不符、原生源码未知、发现外部编辑或 pending.json 时停止，不跳过检查。保留导出目录及同级 .hybrid-debug 备份。需要恢复时先在安装状态使用 Restore owned source files；已编译的二进制不会因此恢复，发布须走原流程和干净目录。

卸载前关闭目标 Editor。仅当本次创建了联接且用户要求撤销时，复核路径和目标后执行下列非递归操作。不要删除独立仓库、已有联接、Library 或其他包。

```powershell
$item = Get-Item -LiteralPath $Link -Force
if (!$Created -or $item.LinkType -ne 'Junction' -or $item.Target -ne $Package -or
    $item.FullName -ne (Join-Path $Project 'Packages/com.hybridclr.native-debugger')) { throw 'Stop: ownership or target mismatch' }
Remove-Item -LiteralPath $Link
```

磁盘引用仅移除本次添加的依赖。让 Unity 重新解析并核对锁文件、编译结果；有并行修改时不得整文件覆盖。只撤销本次新增的本地忽略规则。

## AI 交付格式

```text
工程 / Unity / HybridCLR / 调试器版本：
安装方式和实际指向：
变更文件及保留的本地改动：
包解析 / Unity 编译（日志）：
开发导出 / 原生编译 / 签名安装 / AOT 与热更断点：各填通过、失败或未执行
阻塞原因、下一步、回滚方法：
```
