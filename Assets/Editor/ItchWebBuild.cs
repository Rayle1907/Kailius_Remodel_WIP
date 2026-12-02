using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class ItchWebBuild
{
    private const string MenuScenePath = "Assets/Scenes/Menu.unity";
    private const string FinalScenePath = "Assets/Scenes/Scene_Final_1.unity";

    [MenuItem("Build/Kailius Web Release for itch.io")]
    public static void BuildRelease()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string menuSceneFullPath = Path.Combine(projectRoot, MenuScenePath);
        string finalSceneFullPath = Path.Combine(projectRoot, FinalScenePath);
        EditorBuildSettingsScene[] buildSettingsScenes = EditorBuildSettings.scenes;
        string[] scenes = buildSettingsScenes
            .Where(scene => scene.enabled)
            .Select(scene => scene.path)
            .ToArray();

        if (!scenes.Any(scene => scene == MenuScenePath) || scenes.Length == 0 || scenes[0] != MenuScenePath)
        {
            throw new BuildFailedException("The Web release requires Menu to be the first enabled scene in Build Settings.");
        }

        EditorBuildSettingsScene finalScene = buildSettingsScenes.FirstOrDefault(scene => scene.path == FinalScenePath);
        if (!File.Exists(menuSceneFullPath) || !File.Exists(finalSceneFullPath) || finalScene == null || finalScene.enabled)
        {
            throw new BuildFailedException("The Web release requires Scene_Final_1 to exist and remain disabled in Build Settings.");
        }

        string releaseName = "Kailius-" + PlayerSettings.bundleVersion + "-WebGL-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        string outputRoot = Path.Combine(projectRoot, "Builds", "Web");
        string buildDirectory = Path.Combine(outputRoot, releaseName);
        string zipPath = Path.Combine(outputRoot, releaseName + ".zip");
        Directory.CreateDirectory(outputRoot);

        if (Directory.Exists(buildDirectory) || File.Exists(zipPath))
        {
            throw new BuildFailedException("The Web release output already exists. Choose a new release name before building.");
        }

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = buildDirectory,
            target = BuildTarget.WebGL,
            targetGroup = BuildTargetGroup.WebGL,
            options = BuildOptions.None
        });

        if (report.summary.result != BuildResult.Succeeded)
        {
            throw new BuildFailedException("Web release build failed with result " + report.summary.result + ".");
        }

        string indexPath = Path.Combine(buildDirectory, "index.html");
        if (!File.Exists(indexPath))
        {
            throw new BuildFailedException("The Web release completed without producing index.html.");
        }

        ZipFile.CreateFromDirectory(buildDirectory, zipPath, System.IO.Compression.CompressionLevel.Optimal, false);

        FileInfo[] files = new DirectoryInfo(buildDirectory).GetFiles("*", SearchOption.AllDirectories);
        long uncompressedBytes = files.Sum(file => file.Length);
        long largestFileBytes = files.Length == 0 ? 0 : files.Max(file => file.Length);
        string longestRelativePath = files
            .Select(file => file.FullName.Substring(buildDirectory.Length + 1).Replace(Path.DirectorySeparatorChar, '/'))
            .OrderByDescending(path => path.Length)
            .FirstOrDefault() ?? string.Empty;

        Debug.Log("Web release build succeeded. Scenes: " + string.Join(", ", scenes)
            + ". Files: " + files.Length
            + ". Extracted size: " + uncompressedBytes
            + " bytes. Largest file: " + largestFileBytes
            + " bytes. Longest relative path: " + longestRelativePath.Length
            + " characters. Build: " + buildDirectory
            + ". itch.io ZIP: " + zipPath);
    }
}
