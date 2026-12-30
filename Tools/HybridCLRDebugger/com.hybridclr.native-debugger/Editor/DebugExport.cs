using System;
using System.IO;
using System.Linq;
using HybridCLR.Editor;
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
        string directory, output;
        bool enable, wait, confirmed;


        [MenuItem("Tools/HybridCLR/Native Debugger")]
        static void ShowWindow() => GetWindow<DebugExport>("Native Debugger");

        void OnEnable()
        {
            directory = EditorPrefs.GetString(Key+".dlls","");
            output = EditorPrefs.GetString(Key+".export","");
            wait = EditorPrefs.GetBool(Key+".wait",true);
            enable = confirmed = false;
        }
        void OnGUI()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            EditorGUILayout.LabelField("Target",target.ToString());
            enable = EditorGUILayout.Toggle("Enable (one export)",enable);
            confirmed = EditorGUILayout.Toggle("Local only, unobfuscated",confirmed);
            wait = EditorGUILayout.Toggle("Wait for debugger",wait);
            directory = EditorGUILayout.TextField("DLL/PDB folder",directory);
            output = EditorGUILayout.TextField("HybridDebug-* export",output);
            EditorGUILayout.HelpBox("Use a new empty directory. Blank DLL folder uses HybridCLR settings. Compile the exported solution, Gradle project or Xcode project separately.",MessageType.Info);
            if (GUILayout.Button("Check compatibility")) Execute(target,"check");
            using (new EditorGUI.DisabledScope(!enable || !confirmed))
            {
                if (GUILayout.Button("Export development project")) Execute(target,"build");
                if (GUILayout.Button("Apply / upgrade existing debug export")) Execute(target,"apply");
            }
            if (GUILayout.Button("Restore owned source files")) Execute(target,"restore");
        }
        void Execute(BuildTarget target,string action)
        {
            EditorPrefs.SetString(Key+".dlls",directory);
            EditorPrefs.SetString(Key+".export",output);
            EditorPrefs.SetBool(Key+".wait",wait);
            try
            {
                if (action == "build")
                {
                    var opts = new BuildPlayerOptions {
                        target=target, targetGroup=BuildPipeline.GetBuildTargetGroup(target),
                        options=BuildOptions.Development,
                        scenes=EditorBuildSettings.scenes.Where(x=>x.enabled).Select(x=>x.path).ToArray(),
                        locationPathName=output
                    };
                    Build(opts,directory,wait,true,false);
                }
                else
                {
                    int count = ProcessExport(output,target,directory,action=="check",action=="restore");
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
            bool gradle=EditorUserBuildSettings.exportAsGoogleAndroidProject;
            try
            {
#if UNITY_EDITOR_WIN
                if(target==BuildTarget.StandaloneWindows64) UnityEditor.WindowsStandalone.UserBuildSettings.createSolution=true;
#endif
                if(target==BuildTarget.Android) EditorUserBuildSettings.exportAsGoogleAndroidProject=true;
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
                if(target==BuildTarget.Android) EditorUserBuildSettings.exportAsGoogleAndroidProject=gradle;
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


