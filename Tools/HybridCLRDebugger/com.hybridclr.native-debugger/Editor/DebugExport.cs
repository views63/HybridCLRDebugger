using System;
using System.IO;
using System.Linq;
using HybridCLR;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace HybridDebug
{
    public sealed class DebugExport : EditorWindow
    {
        const string Version = "2022.3.62f3";
        static string Payload => Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(DebugExport).Assembly).resolvedPath,"Native~",Version);
        static string Key => "HybridDebug." + Application.dataPath;
        string directory, output, defaultDirectory, defaultOutput;
        bool enable, wait, confirmed;


        [MenuItem("HybridCLR/Native Debugger")]
        static void ShowWindow() => GetWindow<DebugExport>("Native Debugger");

        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);
        static string ResolvePath(string path) => string.IsNullOrWhiteSpace(path)
            ? path : Path.GetFullPath(Path.Combine(ProjectRoot, path));

        BuildTarget panelTarget;
        void LoadPaths(BuildTarget target)
        {
            panelTarget = target;
            directory = EditorPrefs.GetString(Key+".dlls","");
            defaultDirectory = defaultOutput = null;
            if (string.IsNullOrWhiteSpace(directory))
            {
                var dlls = SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
                directory = defaultDirectory = Path.GetRelativePath(ProjectRoot, ResolvePath(dlls)).Replace('\\','/');
            }
            output = EditorPrefs.GetString(Key+".export","");
            if (string.IsNullOrWhiteSpace(output))
                output = defaultOutput = $"Builds/HybridDebug-{target}-{DateTime.Now:yyyyMMdd-HHmmss}";
        }

        void OnEnable()
        {
            LoadPaths(EditorUserBuildSettings.activeBuildTarget);
            wait = EditorPrefs.GetBool(Key+".wait",true);
            enable = confirmed = false;
        }
        Vector2 scroll;
        void OnGUI()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            if (target != panelTarget) LoadPaths(target);
            using (var view = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = view.scrollPosition;
                EditorGUILayout.LabelField("Target",target.ToString());
                EditorGUILayout.HelpBox("首次使用：先编译当前平台的热更新 DLL 和 PDB，再导出开发工程。无需先点 Check compatibility，它只检查已导出的原生工程。", MessageType.Info);

                EditorGUILayout.LabelField("路径设置", EditorStyles.boldLabel);
                directory = EditorGUILayout.TextField("DLL/PDB folder",directory);
                output = EditorGUILayout.TextField("HybridDebug-* export",output);
                EditorGUILayout.HelpBox("相对路径从 Unity 项目根目录计算。DLL 和同次编译的 PDB 放在同一目录，留空使用 HybridCLR 默认目录。导出目录名须以 HybridDebug- 开头。", MessageType.None);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("导出开发工程", EditorStyles.boldLabel);
                enable = EditorGUILayout.Toggle("Enable (one export)",enable);
                confirmed = EditorGUILayout.Toggle("Local only, unobfuscated",confirmed);
                wait = EditorGUILayout.Toggle("Wait for debugger",wait);
                EditorGUILayout.HelpBox("仅限本地、未混淆的 IL2CPP 开发工程。勾选前两项后可导出或更新。勾选 Wait for debugger 后，程序启动时会等待调试器连接。", MessageType.None);
                using (new EditorGUI.DisabledScope(!enable || !confirmed))
                {
                    if (GUILayout.Button("Export development project")) Execute(target,"build");
                }
                EditorGUILayout.HelpBox("请选择新的空目录。导出后还需用 Visual Studio、Gradle 或 Xcode 编译，再运行并附加调试器。", MessageType.None);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("已有原生工程", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("将导出路径改为已有工程的根目录。Check 只检查兼容性；Apply 写入或更新调试补丁；Restore 只还原补丁管理的源码，不会还原已编译的程序。修改后需重新编译。", MessageType.None);
                if (GUILayout.Button("Check compatibility")) Execute(target,"check");
                using (new EditorGUI.DisabledScope(!enable || !confirmed))
                {
                    if (GUILayout.Button("Apply / upgrade existing debug export")) Execute(target,"apply");
                }
                if (GUILayout.Button("Restore owned source files")) Execute(target,"restore");
            }
        }

        void Execute(BuildTarget target,string action)
        {
            string exportPath;
            try
            {
                exportPath = ResolvePath(output)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                EditorUtility.DisplayDialog("Invalid export path", ex.Message, "OK");
                return;
            }
            if (string.IsNullOrWhiteSpace(exportPath) ||
                !Path.GetFileName(exportPath).StartsWith("HybridDebug-", StringComparison.Ordinal))
            {
                EditorUtility.DisplayDialog("Invalid export folder",
                    "Choose a project folder named HybridDebug-*.", "OK");
                return;
            }
            if (action != "build")
            {
                var native = target == BuildTarget.Android
                    ? "unityLibrary/src/main/Il2CppOutputProject/IL2CPP" : "Il2CppOutputProject/IL2CPP";
                if (!Directory.Exists(Path.Combine(exportPath, native)))
                {
                    EditorUtility.DisplayDialog("Existing source export required",
                        $"No {target} IL2CPP source export found at:\n{exportPath}\n\nSelect an existing HybridDebug-* project or use Export development project first.", "OK");
                    return;
                }
            }

            EditorPrefs.SetString(Key+".dlls",directory == defaultDirectory ? "" : directory);
            EditorPrefs.SetString(Key+".export",output == defaultOutput ? "" : output);
            EditorPrefs.SetBool(Key+".wait",wait);
            try
            {
                if (action == "build")
                {
                    var opts = new BuildPlayerOptions {
                        target=target, targetGroup=BuildPipeline.GetBuildTargetGroup(target),
                        options=BuildOptions.Development,
                        scenes=EditorBuildSettings.scenes.Where(x=>x.enabled).Select(x=>x.path).ToArray(),
                        locationPathName=exportPath
                    };
                    Build(opts,ResolvePath(directory),wait,true,false);
                }
                else
                {
                    int count = ProcessExport(exportPath,target,ResolvePath(directory),action=="check",action=="restore");
                    ShowNotification(new GUIContent("Files: "+count));
                }
            }
            finally { if (action != "check") enable=confirmed=false; }
        }

        static string Platform(BuildTarget target)
        {
            switch(target)
            {
                case BuildTarget.StandaloneWindows64: return "Windows";
                case BuildTarget.Android: return "Android";
                case BuildTarget.iOS: return "iOS";
                default: throw new BuildFailedException("Unsupported native debug target");
            }
        }
        static void RequireVersion()
        {
            if (Application.unityVersion != Version || !SettingsUtil.Enable)
                throw new BuildFailedException("Requires HybridCLR and Unity "+Version);
        }
        static string DllDir(string dir,BuildTarget target) => string.IsNullOrWhiteSpace(dir)
            ? SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target) : dir;

        static int ProcessExport(string path,BuildTarget target,string dllDirectory,bool check,bool restore,bool? wait = null)
        {
            string platform = Platform(target);
            var patch = new ExportPatch(path,Payload,platform);
            if (restore) return patch.Run(null,check,true);
            RequireVersion();
            string boot;
            if (platform=="Android")
            {
                boot = "unityLibrary/src/main/assets/bin/Data/boot.config";
                var launcher = File.ReadAllText(Path.Combine(path,"launcher/build.gradle"));
                var library = File.ReadAllText(Path.Combine(path,"unityLibrary/build.gradle"));
                if (!library.Contains("--enable-debugger") || !library.Contains("arm64-v8a") ||
                    System.Text.RegularExpressions.Regex.IsMatch(launcher,@"minifyEnabled\s*=?\s*true"))
                    throw new BuildFailedException("Require ARM64, --enable-debugger and disabled minification");
            }
            else if (platform=="iOS")
            {
                boot = "Data/boot.config";
                var project=File.ReadAllText(Path.Combine(path,"Unity-iPhone.xcodeproj/project.pbxproj"));
                if (!project.Contains("UnityFramework") || project.Contains("--external-lib-il2-cpp"))
                    throw new BuildFailedException("Expected HybridCLR source compilation");
            }
            else
            {
                if (!Directory.EnumerateFiles(path,"*.sln").Any()) throw new BuildFailedException("Missing Windows solution");
                boot = Directory.EnumerateDirectories(Path.Combine(path,"build/bin"),"*_Data").Select(x=>Path.Combine(x,"boot.config"))
                    .Single();
                if (boot==null) throw new BuildFailedException("Missing development boot.config");
                boot=Path.GetFullPath(boot);
            }
            var flags = File.ReadAllLines(Path.Combine(path,boot));
            if (!flags.Contains("player-connection-debug=1") ||
                (wait.HasValue && !flags.Contains("wait-for-managed-debugger="+(wait.Value ? "1" : "0"))))
                throw new BuildFailedException("Check Script Debugging and Wait For Managed Debugger in boot.config");
            return patch.Run(Symbols.Collect(DllDir(dllDirectory,target),SettingsUtil.HotUpdateAssemblyNamesExcludePreserved),check);
        }

        // Deliberately opt-in: existing BuildPipeline calls do not inherit panel state.
        public static BuildReport Build(BuildPlayerOptions options,string dllDirectory,bool wait,bool localDevelopment,bool obfuscated)
        {
            RequireVersion();
            var target=options.target;
            Platform(target);
            var group=BuildPipeline.GetBuildTargetGroup(target);
            if (!localDevelopment || obfuscated || (options.extraScriptingDefines ?? Array.Empty<string>()).Any(x=>x.ToUpperInvariant().Contains("OBFUZ")) || !options.options.HasFlag(BuildOptions.Development) ||
                options.options.HasFlag(BuildOptions.AutoRunPlayer) || target!=EditorUserBuildSettings.activeBuildTarget ||
                PlayerSettings.GetScriptingBackend(group)!=ScriptingImplementation.IL2CPP ||
                (target==BuildTarget.Android && PlayerSettings.Android.targetArchitectures!=AndroidArchitecture.ARM64))
                throw new BuildFailedException("Only local, unobfuscated IL2CPP development exports are supported");
            Symbols.Collect(DllDir(dllDirectory,target),SettingsUtil.HotUpdateAssemblyNamesExcludePreserved);
            string path=Path.GetFullPath(options.locationPathName);
            if (!Path.GetFileName(path).StartsWith("HybridDebug-",StringComparison.Ordinal) ||
                Directory.Exists(path+".hybrid-debug") || (Directory.Exists(path)&&Directory.EnumerateFileSystemEntries(path).Any()))
                throw new BuildFailedException("Choose a fresh HybridDebug-* output");
            options.locationPathName=target==BuildTarget.StandaloneWindows64 ? Path.Combine(path,"DebugPlayer.exe") : path;
            options.options |= BuildOptions.AllowDebugging;
            if(wait) options.options|=BuildOptions.WaitForPlayerConnection;
            else options.options &= ~BuildOptions.WaitForPlayerConnection;
            if(target==BuildTarget.Android) options.options|=BuildOptions.AcceptExternalModificationsToPlayer;
#if UNITY_EDITOR_WIN
            bool old=UnityEditor.WindowsStandalone.UserBuildSettings.createSolution;
#else
            if(target==BuildTarget.StandaloneWindows64) throw new BuildFailedException("Windows host required");
#endif
            bool oldWait = EditorUserBuildSettings.waitForManagedDebugger;
            bool gradle=EditorUserBuildSettings.exportAsGoogleAndroidProject;
            try
            {
#if UNITY_EDITOR_WIN
                if(target==BuildTarget.StandaloneWindows64) UnityEditor.WindowsStandalone.UserBuildSettings.createSolution=true;
#endif
                if(target==BuildTarget.Android) EditorUserBuildSettings.exportAsGoogleAndroidProject=true;
                EditorUserBuildSettings.waitForManagedDebugger = wait;
                var report=BuildPipeline.BuildPlayer(options);
                if(report.summary.result!=BuildResult.Succeeded) throw new BuildFailedException("Unity export failed");
                ProcessExport(path,target,dllDirectory,false,false,wait);
                if(ProcessExport(path,target,dllDirectory,true,false)!=0) throw new BuildFailedException("Patch verification failed");
                Debug.Log("HybridDebug: source export ready. Native compilation and signing still required: "+path);
                return report;
            }
            finally
            {
#if UNITY_EDITOR_WIN
                if(target==BuildTarget.StandaloneWindows64) UnityEditor.WindowsStandalone.UserBuildSettings.createSolution=old;
#endif
                if(target==BuildTarget.Android) EditorUserBuildSettings.waitForManagedDebugger = oldWait;
                EditorUserBuildSettings.exportAsGoogleAndroidProject=gradle;
            }
        }
    }
    internal sealed class ReleaseGuard : IPreprocessBuildWithReport {
        public int callbackOrder => -9999;
        public void OnPreprocessBuild(BuildReport report)
        {
            string outputPath = report.summary.outputPath;
            if(string.IsNullOrEmpty(outputPath)) return;
            for(var p=Path.GetFullPath(outputPath);p!=null;p=Path.GetDirectoryName(p))
                if(Directory.Exists(p+".hybrid-debug") ||
                    Directory.Exists(Path.Combine(p,"unityLibrary/src/main/assets/HybridDebug")) ||
                    Directory.Exists(Path.Combine(p,"Data/Raw/HybridDebug")) ||
                    Directory.Exists(Path.Combine(p,"build/bin/x64/Release/HybridDebug")) || File.Exists(Path.Combine(p,"Il2CppOutputProject/IL2CPP/libil2cpp/vm-utils/HybridSymbols.inl")) ||
                    File.Exists(Path.Combine(p,"unityLibrary/src/main/Il2CppOutputProject/IL2CPP/libil2cpp/vm-utils/HybridSymbols.inl")))
                    throw new BuildFailedException("Use a clean output outside a debug export: "+p);
        }
    }
}


