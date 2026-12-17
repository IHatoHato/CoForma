using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace CoForma.Build.Editor
{
    // Bee launches BuildPlayerDataGenerator and Roslyn as .NET child processes.
    // Constrain those workers for Android builds only. No machine or user settings.
    internal sealed class AndroidCompilerBudget : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        const string Prefix = "CoForma.AndroidCompilerBudget.";
        const string Count = "DOTNET_PROCESSOR_COUNT";
        const string Stack = "DOTNET_DefaultStackSize";

        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android) return;
            if (SessionState.GetBool(Prefix + "active", false)) Restore();

            string count = Environment.GetEnvironmentVariable(Count);
            string stack = Environment.GetEnvironmentVariable(Stack);
            SessionState.SetString(Prefix + Count, count ?? "");
            SessionState.SetString(Prefix + Stack, stack ?? "");
            SessionState.SetBool(Prefix + "active", true);
            WatchBuild();
            if ((!int.TryParse(count, out int limit) || limit > 4) && Environment.ProcessorCount > 4)
                Environment.SetEnvironmentVariable(Count, "4");
            // CoreCLR parses stack sizes in hexadecimal. Reserve 8 MiB per worker.
            if (string.IsNullOrEmpty(stack))
                Environment.SetEnvironmentVariable(Stack, "800000");
        }

        // A failed or cancelled build can skip OnPostprocessBuild. SessionState also
        // survives a script domain reload between the two build callbacks.
        [InitializeOnLoadMethod]
        static void WatchBuild()
        {
            if (!SessionState.GetBool(Prefix + "active", false)) return;
            EditorApplication.update -= RestoreWhenIdle;
            EditorApplication.update += RestoreWhenIdle;
        }

        static void RestoreWhenIdle()
        {
            if (!BuildPipeline.isBuildingPlayer) Restore();
        }

        public void OnPostprocessBuild(BuildReport report) => Restore();

        static void Restore()
        {
            EditorApplication.update -= RestoreWhenIdle;
            if (!SessionState.GetBool(Prefix + "active", false)) return;
            foreach (string key in new[] { Count, Stack })
            {
                string previous = SessionState.GetString(Prefix + key, "");
                Environment.SetEnvironmentVariable(key, previous.Length == 0 ? null : previous);
                SessionState.EraseString(Prefix + key);
            }
            SessionState.EraseBool(Prefix + "active");
        }
    }
}
