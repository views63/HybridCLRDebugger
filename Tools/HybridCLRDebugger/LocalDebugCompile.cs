using System;
using UnityEditor;
using HybridCLR.Editor.Commands;

public static class LocalDebugCompile
{
    public static void Run()
    {
        const BuildTarget target = BuildTarget.StandaloneWindows64;
        var path = Environment.GetEnvironmentVariable("SAMPLE_DLL_STAGE");
        if (!UnityEngine.Application.isBatchMode || string.IsNullOrEmpty(path) ||
            EditorUserBuildSettings.activeBuildTarget != target ||
            PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone) != ScriptingImplementation.IL2CPP)
            throw new InvalidOperationException("Expected Windows IL2CPP batch compilation.");
        var debug = EditorUserBuildSettings.allowDebugging;
        try
        {
            EditorUserBuildSettings.allowDebugging = true;
            CompileDllCommand.CompileDll(path, target, true);
        }
        finally
        {
            EditorUserBuildSettings.allowDebugging = debug;
        }
    }
}
