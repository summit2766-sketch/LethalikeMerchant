using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;

public static class MakeBuild
{
    [MenuItem("Dungeon Merchant/Build Windows")]
    public static void Windows()
    {
        string target = Environment.GetEnvironmentVariable("DUNGEON_PLAYER_PATH");
        if (string.IsNullOrWhiteSpace(target))
            target = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath,
                "../Builds/Windows/DungeonMerchant.exe"));
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { "Assets/Scenes/Guild.unity" },
            locationPathName = target,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new Exception("Windows build failed: " + report.summary.result);
    }
}
