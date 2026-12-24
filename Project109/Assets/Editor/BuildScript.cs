using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 클린 체크아웃 및 헤드리스 CI 환경에서 재현 가능한 플레이어 빌드를 수행하는 표준 빌드 스크립트입니다.
/// 실행 순서: ① XLua GenAll 및 link.xml 검증 → ② Addressables 콘텐츠 빌드 및 오류 검증 → ③ BuildPipeline.BuildPlayer 및 BuildReport 검증.
/// CLI 예시: Unity.exe -batchmode -quit -projectPath Project109 -buildTarget Win64 -executeMethod BuildScript.BuildWindows64Development
/// </summary>
public static class BuildScript
{
    private const string XLuaLinkXmlRelativePath = "Assets/XLua/Gen/link.xml";
    private const string DefaultWindowsDevOutput = "Builds/Windows64_Dev/Project109.exe";
    private const string DefaultWindowsReleaseOutput = "Builds/Windows64_Release/Project109.exe";
    private const string DefaultAndroidDevOutput = "Builds/Android_Dev/Project109.apk";
    private const string DefaultAndroidReleaseOutput = "Builds/Android_Release/Project109.apk";

    [MenuItem("Tools/Project109/Build/Windows x64 (Development)")]
    public static void BuildWindows64Development()
    {
        ExecuteBuild(
            BuildTarget.StandaloneWindows64,
            ResolveOutputPath(DefaultWindowsDevOutput),
            isDevelopment: true);
    }

    [MenuItem("Tools/Project109/Build/Windows x64 (Release)")]
    public static void BuildWindows64Release()
    {
        ExecuteBuild(
            BuildTarget.StandaloneWindows64,
            ResolveOutputPath(DefaultWindowsReleaseOutput),
            isDevelopment: false);
    }

    [MenuItem("Tools/Project109/Build/Android (Development)")]
    public static void BuildAndroidDevelopment()
    {
        ExecuteBuild(
            BuildTarget.Android,
            ResolveOutputPath(DefaultAndroidDevOutput),
            isDevelopment: true);
    }

    [MenuItem("Tools/Project109/Build/Android (Release)")]
    public static void BuildAndroidRelease()
    {
        ExecuteBuild(
            BuildTarget.Android,
            ResolveOutputPath(DefaultAndroidReleaseOutput),
            isDevelopment: false);
    }

    /// <summary>
    /// 3단계 전처리·빌드 파이프라인을 엄격한 순서로 실행합니다.
    /// </summary>
    public static void ExecuteBuild(BuildTarget target, string outputPath, bool isDevelopment)
    {
        string modeLabel = isDevelopment ? "Development" : "Release";
        Debug.Log($"[BuildScript] 빌드 파이프라인 시작 (Target={target}, Mode={modeLabel}, Output={outputPath})");

        if (EditorUserBuildSettings.activeBuildTarget != target)
        {
            Debug.LogWarning(
                $"[BuildScript] 현재 ActiveBuildTarget({EditorUserBuildSettings.activeBuildTarget})이 요청 타깃({target})과 다릅니다. " +
                "배치 모드 실행 시 '-buildTarget' CLI 인자를 함께 지정해 주세요.");
        }

        // ① XLua 코드젠 실행 및 link.xml 산출물 검증
        RunAndVerifyXLuaCodeGen();

        // ② Addressables 콘텐츠 명시 빌드 및 오류 검증
        RunAndVerifyAddressablesBuild();

        // ③ 플레이어 빌드 실행 및 BuildReport 결과 검증
        RunAndVerifyPlayerBuild(target, outputPath, isDevelopment);

        Debug.Log($"[BuildScript] 빌드 파이프라인 완료 (Target={target}, Mode={modeLabel}, Output={outputPath})");
    }

    private static void RunAndVerifyXLuaCodeGen()
    {
        Debug.Log("[BuildScript] 1/3 XLua Generator.GenAll() 실행 중...");
        CSObjectWrapEditor.Generator.GenAll();

        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        string linkXmlFullPath = Path.Combine(projectRoot, XLuaLinkXmlRelativePath);
        if (!File.Exists(linkXmlFullPath))
        {
            throw new InvalidOperationException(
                $"[BuildScript] XLua 코드젠 검증 실패: '{XLuaLinkXmlRelativePath}' 파일을 찾을 수 없습니다. ({linkXmlFullPath})");
        }

        long length = new FileInfo(linkXmlFullPath).Length;
        if (length <= 0)
        {
            throw new InvalidOperationException(
                $"[BuildScript] XLua 코드젠 검증 실패: '{XLuaLinkXmlRelativePath}' 파일이 비어 있습니다.");
        }

        Debug.Log($"[BuildScript] 1/3 XLua 코드젠 완료 ({XLuaLinkXmlRelativePath}, {length} bytes)");
    }

    private static void RunAndVerifyAddressablesBuild()
    {
        Debug.Log("[BuildScript] 2/3 Addressables BuildPlayerContent() 실행 중...");
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings == null)
        {
            throw new InvalidOperationException(
                "[BuildScript] Addressables 설정(AddressableAssetSettingsDefaultObject.Settings)을 찾을 수 없습니다.");
        }

        if (settings.BuildAddressablesWithPlayerBuild == AddressableAssetSettings.PlayerBuildOption.PreferencesValue)
        {
            Debug.LogWarning(
                "[BuildScript] Addressables m_BuildAddressablesWithPlayerBuild가 PreferencesValue(0)로 되어 있습니다. " +
                "프로젝트 표준 정책(DoNotBuildWithPlayer=2)으로 고정하는 것을 권장합니다.");
        }

        AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult addrResult);
        if (addrResult == null)
        {
            throw new InvalidOperationException("[BuildScript] Addressables 빌드 결과가 null입니다.");
        }

        if (!string.IsNullOrEmpty(addrResult.Error))
        {
            throw new InvalidOperationException($"[BuildScript] Addressables 콘텐츠 빌드 실패: {addrResult.Error}");
        }

        Debug.Log($"[BuildScript] 2/3 Addressables 콘텐츠 빌드 완료 (Duration={addrResult.Duration:F1}s, Output={addrResult.OutputPath})");
    }

    private static void RunAndVerifyPlayerBuild(BuildTarget target, string outputPath, bool isDevelopment)
    {
        Debug.Log("[BuildScript] 3/3 BuildPipeline.BuildPlayer() 실행 중...");

        string[] scenes = EditorBuildSettings.scenes
            .Where(s => s != null && s.enabled && !string.IsNullOrEmpty(s.path))
            .Select(s => s.path)
            .ToArray();

        if (scenes.Length == 0)
        {
            throw new InvalidOperationException(
                "[BuildScript] EditorBuildSettings.scenes에 활성화된 빌드 씬이 0개입니다.");
        }

        string outputDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        BuildOptions buildOptions = isDevelopment
            ? BuildOptions.Development
            : BuildOptions.None;

        var playerOptions = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = outputPath,
            target = target,
            options = buildOptions
        };

        BuildReport report = BuildPipeline.BuildPlayer(playerOptions);
        if (report == null)
        {
            throw new InvalidOperationException("[BuildScript] BuildPipeline.BuildPlayer 반환값이 null입니다.");
        }

        BuildSummary summary = report.summary;
        if (summary.result != BuildResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"[BuildScript] 플레이어 빌드 실패: Result={summary.result}, Errors={summary.totalErrors}, Warnings={summary.totalWarnings}");
        }

        Debug.Log(
            $"[BuildScript] 3/3 플레이어 빌드 성공: {summary.totalSize} bytes, " +
            $"Duration={summary.totalTime.TotalSeconds:F1}s, Warnings={summary.totalWarnings}, Path={summary.outputPath}");
    }

    private static string ResolveOutputPath(string defaultRelativePath)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "-outputPath", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                return args[i + 1];
            }
        }

        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        return Path.Combine(projectRoot, defaultRelativePath);
    }
}
