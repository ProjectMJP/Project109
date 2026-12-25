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
/// 실행 순서: ① XLua 잔재 정리·GenAll 및 핵심 산출물/도메인 로드 검증 → ② Addressables 콘텐츠 빌드 및 오류 검증 → ③ BuildPipeline.BuildPlayer 및 BuildReport 검증.
/// 클린 체크아웃(Assets/XLua/Gen 미존재) 2-Phase CLI 예시:
///   1) Unity.exe -batchmode -quit -projectPath Project109 -buildTarget Win64 -executeMethod BuildScript.GenerateXLuaCode
///   2) Unity.exe -batchmode -quit -projectPath Project109 -buildTarget Win64 -executeMethod BuildScript.BuildWindows64Development
/// </summary>
public static class BuildScript
{
    private const string XLuaGenRelativeDirectory = "Assets/XLua/Gen";
    private const string DefaultWindowsDevOutput = "Builds/Windows64_Dev/Project109.exe";
    private const string DefaultWindowsReleaseOutput = "Builds/Windows64_Release/Project109.exe";
    private const string DefaultAndroidDevOutput = "Builds/Android_Dev/Project109.apk";
    private const string DefaultAndroidReleaseOutput = "Builds/Android_Release/Project109.apk";

    internal static readonly string[] RequiredXLuaArtifactFileNames =
    {
        "link.xml",
        "DelegatesGensBridge.cs",
        "XLuaGenAutoRegister.cs"
    };

    [MenuItem("Tools/Project109/Build/1. Generate XLua Code (Clean Checkout Pre-Step)")]
    public static void GenerateXLuaCode()
    {
        Debug.Log("[BuildScript] XLua 1단계 코드젠 파이프라인 시작 (클린 체크아웃 전처리)");
        RunAndVerifyXLuaCodeGen();
        Debug.Log(
            $"[BuildScript] XLua 1단계 코드젠 파이프라인 완료 " +
            $"(Editor AppDomain DelegateBridge.Gen_Flag={XLua.DelegateBridge.Gen_Flag})");
    }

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
        string projectRoot = GetProjectRoot();
        string normalizedOutputPath = NormalizeOutputPath(outputPath, projectRoot);
        string modeLabel = isDevelopment ? "Development" : "Release";

        Debug.Log($"[BuildScript] 빌드 파이프라인 시작 (Target={target}, Mode={modeLabel}, Output={normalizedOutputPath})");

        // 활성 빌드 타깃 불일치 시 잘못된 플랫폼 Addressables·스크립팅 디파인 혼입을 막기 위해 즉시 차단
        ValidateActiveBuildTarget(EditorUserBuildSettings.activeBuildTarget, target, Application.isBatchMode);

        // ① XLua 잔재 정리·코드젠 실행, 핵심 산출물 검증 및 Editor AppDomain 로드 상태 확인
        RunAndVerifyXLuaCodeGen();
        EnsureXLuaCodeGenLoadedInEditorDomain(XLua.DelegateBridge.Gen_Flag);

        // ② Addressables 콘텐츠 명시 빌드 및 오류 검증
        RunAndVerifyAddressablesBuild();

        // ③ 플레이어 빌드 실행 및 BuildReport 결과 검증
        RunAndVerifyPlayerBuild(target, normalizedOutputPath, isDevelopment);

        Debug.Log($"[BuildScript] 빌드 파이프라인 완료 (Target={target}, Mode={modeLabel}, Output={normalizedOutputPath})");
    }

    private static void RunAndVerifyXLuaCodeGen()
    {
        string projectRoot = GetProjectRoot();
        string xluaGenDirectory = Path.Combine(projectRoot, XLuaGenRelativeDirectory);

        Debug.Log($"[BuildScript] 1/3 XLua 기존 코드젠 잔재 정리 중... ({XLuaGenRelativeDirectory})");
        CleanXLuaGenDirectory(xluaGenDirectory);

        Debug.Log("[BuildScript] 1/3 XLua Generator.GenAll() 실행 중...");
        CSObjectWrapEditor.Generator.GenAll();

        VerifyXLuaGeneratedArtifacts(xluaGenDirectory);

        string linkXmlPath = Path.Combine(xluaGenDirectory, "link.xml");
        long linkXmlLength = new FileInfo(linkXmlPath).Length;
        Debug.Log(
            $"[BuildScript] 1/3 XLua 코드젠 완료 ({XLuaGenRelativeDirectory}/link.xml, {linkXmlLength} bytes; " +
            $"필수 산출물 {RequiredXLuaArtifactFileNames.Length}종 검증 통과)");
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

        ValidateAddressablesPlayerBuildOption(settings.BuildAddressablesWithPlayerBuild);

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
        return ResolveOutputPath(Environment.GetCommandLineArgs(), GetProjectRoot(), defaultRelativePath);
    }

    private static string GetProjectRoot()
    {
        return Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
    }

    internal static void ValidateActiveBuildTarget(
        BuildTarget activeBuildTarget,
        BuildTarget requestedTarget,
        bool isBatchMode)
    {
        if (activeBuildTarget == requestedTarget)
        {
            return;
        }

        string guidance = isBatchMode
            ? $"배치 모드에서는 '-buildTarget {GetCliBuildTargetHint(requestedTarget)}' 인자를 지정해 Unity를 기동하세요."
            : "Unity 에디터(File > Build Profiles)에서 대상 플랫폼으로 먼저 전환한 뒤 빌드를 실행하세요.";

        throw new InvalidOperationException(
            $"[BuildScript] 활성 빌드 타깃 불일치: ActiveBuildTarget={activeBuildTarget}, RequestedTarget={requestedTarget}. " +
            $"Addressables 콘텐츠와 스크립팅 디파인이 ActiveBuildTarget 기준으로 빌드되므로 중단합니다. {guidance}");
    }

    internal static void CleanXLuaGenDirectory(string xluaGenDirectory)
    {
        if (string.IsNullOrWhiteSpace(xluaGenDirectory) || !Directory.Exists(xluaGenDirectory))
        {
            return;
        }

        foreach (string filePath in Directory.GetFiles(xluaGenDirectory))
        {
            File.Delete(filePath);
        }

        foreach (string subDir in Directory.GetDirectories(xluaGenDirectory))
        {
            Directory.Delete(subDir, recursive: true);
        }
    }

    internal static void VerifyXLuaGeneratedArtifacts(string xluaGenDirectory)
    {
        if (string.IsNullOrWhiteSpace(xluaGenDirectory) || !Directory.Exists(xluaGenDirectory))
        {
            throw new InvalidOperationException(
                $"[BuildScript] XLua 코드젠 검증 실패: 생성 디렉터리를 찾을 수 없습니다. ({xluaGenDirectory})");
        }

        foreach (string fileName in RequiredXLuaArtifactFileNames)
        {
            string fullPath = Path.Combine(xluaGenDirectory, fileName);
            if (!File.Exists(fullPath))
            {
                throw new InvalidOperationException(
                    $"[BuildScript] XLua 코드젠 검증 실패: 필수 산출물 '{XLuaGenRelativeDirectory}/{fileName}' 파일을 찾을 수 없습니다. ({fullPath})");
            }

            long length = new FileInfo(fullPath).Length;
            if (length <= 0 || string.IsNullOrWhiteSpace(File.ReadAllText(fullPath, System.Text.Encoding.UTF8)))
            {
                throw new InvalidOperationException(
                    $"[BuildScript] XLua 코드젠 검증 실패: 필수 산출물 '{XLuaGenRelativeDirectory}/{fileName}' 파일이 비어 있습니다. ({fullPath})");
            }
        }
    }

    internal static void EnsureXLuaCodeGenLoadedInEditorDomain(bool isGenFlagLoaded)
    {
        if (isGenFlagLoaded)
        {
            return;
        }

        throw new InvalidOperationException(
            "[BuildScript] XLua 코드젠 산출물은 생성되었으나 현재 Editor AppDomain에 컴파일·로드되지 않았습니다 " +
            "(XLua.DelegateBridge.Gen_Flag == false). 그대로 BuildPlayer를 진행하면 XLua PostProcessBuild(CheckGenerate)에서 실패합니다. " +
            "클린 체크아웃 환경에서는 먼저 '-executeMethod BuildScript.GenerateXLuaCode'로 1단계 코드젠을 실행한 뒤, " +
            "새 Unity 프로세스(또는 에디터 도메인 리로드 완료 후)에서 빌드 엔트리포인트를 실행하세요.");
    }

    internal static void ValidateAddressablesPlayerBuildOption(
        AddressableAssetSettings.PlayerBuildOption option)
    {
        if (option == AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer)
        {
            return;
        }

        string reason = option == AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer
            ? "BuildPlayer 내부에서 Addressables 이중 빌드가 발생합니다."
            : "머신별 Editor Preferences에 의존해 빌드 재현성이 깨집니다.";

        throw new InvalidOperationException(
            $"[BuildScript] Addressables m_BuildAddressablesWithPlayerBuild 정책 위반: 현재값={option}({(int)option}). " +
            $"{reason} AddressableAssetSettings.asset에서 DoNotBuildWithPlayer(2)로 고정하세요.");
    }

    internal static string ResolveOutputPath(string[] args, string projectRoot, string defaultRelativePath)
    {
        if (args != null)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], "-outputPath", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException(
                        "[BuildScript] '-outputPath' CLI 인자 뒤에 출력 경로 값이 누락되었습니다.");
                }

                string rawValue = args[i + 1];
                if (string.IsNullOrWhiteSpace(rawValue) || rawValue.TrimStart().StartsWith("-", StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        $"[BuildScript] '-outputPath' CLI 인자에 유효하지 않은 값('{rawValue}')이 전달되었습니다.");
                }

                return NormalizeOutputPath(rawValue.Trim(), projectRoot);
            }
        }

        return NormalizeOutputPath(defaultRelativePath, projectRoot);
    }

    internal static string NormalizeOutputPath(string rawPath, string projectRoot)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            throw new ArgumentException("[BuildScript] 빌드 출력 경로가 비어 있습니다.", nameof(rawPath));
        }

        string trimmed = rawPath.Trim();
        if (Path.IsPathRooted(trimmed))
        {
            return Path.GetFullPath(trimmed);
        }

        if (string.IsNullOrWhiteSpace(projectRoot))
        {
            return Path.GetFullPath(trimmed);
        }

        return Path.GetFullPath(Path.Combine(projectRoot, trimmed));
    }

    private static string GetCliBuildTargetHint(BuildTarget target)
    {
        switch (target)
        {
            case BuildTarget.StandaloneWindows64:
                return "Win64";
            case BuildTarget.Android:
                return "Android";
            default:
                return target.ToString();
        }
    }
}
