using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

/// <summary>
/// macOS(Apple Silicon)版のグラフィックを作る。メニューの Tools/Build/macOS、またはバッチモードの
/// `-buildTarget OSXUniversal -executeMethod MacBuild.Build` で実行する。Windows のエディタでも Mac Build Support(Mono)があれば作れる。
/// 出力は Builds/Mac/Realcity.app(git 管理外)。配布物ではこれを Tauri の .app の Contents/Resources/Graphics/ に入れる。
/// アーキテクチャは文字列の設定で指定し、Mac Build Support の無いエディタでもこのスクリプトをコンパイルできるようにする。
/// </summary>
public static class MacBuild
{
    private const string OutputDir = "Builds/Mac";

    [MenuItem("Tools/Build/macOS")]
    public static void Build()
    {
        string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
        if (scenes.Length == 0)
            throw new BuildFailedException("ビルド対象のシーンがありません。");

        EditorUserBuildSettings.SetPlatformSettings(BuildPipeline.GetBuildTargetName(BuildTarget.StandaloneOSX), "Architecture", "ARM64");
        TerrainBuildShaders.EnsureIncluded();

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = Path.Combine(OutputDir, "Realcity.app"),
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None,
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"macOS ビルドに失敗しました: {report.summary.result}");
        UnityEngine.Debug.Log($"MacBuild: {Path.GetFullPath(OutputDir)} に出力しました");
    }
}
