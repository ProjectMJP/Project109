using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;

/// <summary>
/// [158] 표준 헤드리스 빌드 스크립트(BuildScript)의 타깃 검증, XLua 2-Phase 가드·산출물 검증,
/// Addressables 빌드 정책 검증 및 CLI 출력 경로 정규화 로직에 대한 EditMode 단위 테스트입니다.
/// </summary>
[TestFixture]
public class BuildScriptTests
{
    private string _tempDir;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "Project109_BuildScriptTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public void ResolveOutputPath_NoCliArg_NormalizesDefaultRelativePathUnderProjectRoot()
    {
        string projectRoot = Path.Combine(_tempDir, "Project109");
        string resolved = BuildScript.ResolveOutputPath(
            new[] { "Unity.exe", "-batchmode", "-quit" },
            projectRoot,
            "Builds/Windows64_Dev/Project109.exe");

        string expected = Path.GetFullPath(Path.Combine(projectRoot, "Builds/Windows64_Dev/Project109.exe"));
        Assert.AreEqual(expected, resolved);
    }

    [Test]
    public void ResolveOutputPath_RelativeCliArg_NormalizesUnderProjectRoot()
    {
        string projectRoot = Path.Combine(_tempDir, "Project109");
        string resolved = BuildScript.ResolveOutputPath(
            new[] { "Unity.exe", "-outputPath", "Builds/Custom/Game.exe", "-quit" },
            projectRoot,
            "Builds/Windows64_Dev/Project109.exe");

        string expected = Path.GetFullPath(Path.Combine(projectRoot, "Builds/Custom/Game.exe"));
        Assert.AreEqual(expected, resolved);
    }

    [Test]
    public void ResolveOutputPath_AbsoluteCliArg_ReturnsNormalizedAbsolutePath()
    {
        string projectRoot = Path.Combine(_tempDir, "Project109");
        string absoluteTarget = Path.Combine(_tempDir, "Out", "Project109.exe");
        string resolved = BuildScript.ResolveOutputPath(
            new[] { "Unity.exe", "-outputPath", absoluteTarget },
            projectRoot,
            "Builds/Windows64_Dev/Project109.exe");

        Assert.AreEqual(Path.GetFullPath(absoluteTarget), resolved);
    }

    [Test]
    public void ResolveOutputPath_MissingValueAtEnd_ThrowsArgumentException()
    {
        string projectRoot = Path.Combine(_tempDir, "Project109");
        Assert.Throws<ArgumentException>(() =>
            BuildScript.ResolveOutputPath(
                new[] { "Unity.exe", "-batchmode", "-outputPath" },
                projectRoot,
                "Builds/Windows64_Dev/Project109.exe"));
    }

    [Test]
    public void ResolveOutputPath_FollowedByAnotherFlag_ThrowsArgumentException()
    {
        string projectRoot = Path.Combine(_tempDir, "Project109");
        Assert.Throws<ArgumentException>(() =>
            BuildScript.ResolveOutputPath(
                new[] { "Unity.exe", "-outputPath", "-quit" },
                projectRoot,
                "Builds/Windows64_Dev/Project109.exe"));
    }

    [Test]
    public void ValidateActiveBuildTarget_MatchingTarget_DoesNotThrow()
    {
        Assert.DoesNotThrow(() =>
            BuildScript.ValidateActiveBuildTarget(
                BuildTarget.StandaloneWindows64,
                BuildTarget.StandaloneWindows64,
                isBatchMode: true));
    }

    [Test]
    public void ValidateActiveBuildTarget_MismatchInBatchMode_ThrowsWithCliHint()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            BuildScript.ValidateActiveBuildTarget(
                BuildTarget.StandaloneWindows64,
                BuildTarget.Android,
                isBatchMode: true));

        StringAssert.Contains("-buildTarget Android", ex.Message);
    }

    [Test]
    public void ValidateActiveBuildTarget_MismatchInEditor_ThrowsWithPlatformSwitchHint()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            BuildScript.ValidateActiveBuildTarget(
                BuildTarget.Android,
                BuildTarget.StandaloneWindows64,
                isBatchMode: false));

        StringAssert.Contains("Build Profiles", ex.Message);
    }

    [Test]
    public void ValidateAddressablesPlayerBuildOption_DoNotBuildWithPlayer_DoesNotThrow()
    {
        Assert.DoesNotThrow(() =>
            BuildScript.ValidateAddressablesPlayerBuildOption(
                AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer));
    }

    [Test]
    public void ValidateAddressablesPlayerBuildOption_PreferencesOrBuildWithPlayer_Throws()
    {
        var prefEx = Assert.Throws<InvalidOperationException>(() =>
            BuildScript.ValidateAddressablesPlayerBuildOption(
                AddressableAssetSettings.PlayerBuildOption.PreferencesValue));
        StringAssert.Contains("Preferences", prefEx.Message);

        var doubleBuildEx = Assert.Throws<InvalidOperationException>(() =>
            BuildScript.ValidateAddressablesPlayerBuildOption(
                AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer));
        StringAssert.Contains("이중 빌드", doubleBuildEx.Message);
    }

    [Test]
    public void CleanXLuaGenDirectory_RemovesStaleFilesAndSubdirectories()
    {
        string genDir = Path.Combine(_tempDir, "Gen");
        string subDir = Path.Combine(genDir, "Nested");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(genDir, "StaleWrap.cs"), "// stale", Encoding.UTF8);
        File.WriteAllText(Path.Combine(subDir, "NestedWrap.cs"), "// nested", Encoding.UTF8);

        BuildScript.CleanXLuaGenDirectory(genDir);

        Assert.IsTrue(Directory.Exists(genDir));
        Assert.IsEmpty(Directory.GetFiles(genDir));
        Assert.IsEmpty(Directory.GetDirectories(genDir));
    }

    [Test]
    public void VerifyXLuaGeneratedArtifacts_AllRequiredFilesNonEmpty_DoesNotThrow()
    {
        string genDir = Path.Combine(_tempDir, "GenValid");
        Directory.CreateDirectory(genDir);
        foreach (string fileName in BuildScript.RequiredXLuaArtifactFileNames)
        {
            File.WriteAllText(Path.Combine(genDir, fileName), "content", Encoding.UTF8);
        }

        Assert.DoesNotThrow(() => BuildScript.VerifyXLuaGeneratedArtifacts(genDir));
    }

    [Test]
    public void VerifyXLuaGeneratedArtifacts_MissingOrEmptyRequiredFile_Throws()
    {
        string missingDir = Path.Combine(_tempDir, "GenMissing");
        Directory.CreateDirectory(missingDir);
        File.WriteAllText(Path.Combine(missingDir, "link.xml"), "<linker/>", Encoding.UTF8);

        var missingEx = Assert.Throws<InvalidOperationException>(() =>
            BuildScript.VerifyXLuaGeneratedArtifacts(missingDir));
        StringAssert.Contains("DelegatesGensBridge.cs", missingEx.Message);

        string emptyDir = Path.Combine(_tempDir, "GenEmpty");
        Directory.CreateDirectory(emptyDir);
        File.WriteAllText(Path.Combine(emptyDir, "link.xml"), string.Empty, Encoding.UTF8);
        File.WriteAllText(Path.Combine(emptyDir, "DelegatesGensBridge.cs"), "// ok", Encoding.UTF8);
        File.WriteAllText(Path.Combine(emptyDir, "XLuaGenAutoRegister.cs"), "// ok", Encoding.UTF8);

        var emptyEx = Assert.Throws<InvalidOperationException>(() =>
            BuildScript.VerifyXLuaGeneratedArtifacts(emptyDir));
        StringAssert.Contains("비어 있습니다", emptyEx.Message);
    }

    [Test]
    public void EnsureXLuaCodeGenLoadedInEditorDomain_FalseFlag_ThrowsWithTwoPhaseGuidance()
    {
        Assert.DoesNotThrow(() => BuildScript.EnsureXLuaCodeGenLoadedInEditorDomain(true));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            BuildScript.EnsureXLuaCodeGenLoadedInEditorDomain(false));
        StringAssert.Contains("BuildScript.GenerateXLuaCode", ex.Message);
    }

    [Test]
    public void AddressableAssetSettings_DefaultAsset_FixesDoNotBuildWithPlayerPolicy()
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
        Assert.IsTrue(settings != null, "AddressableAssetSettingsDefaultObject.Settings를 찾을 수 없습니다.");
        Assert.AreEqual(
            AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer,
            settings.BuildAddressablesWithPlayerBuild,
            "프로젝트 표준 정책에 따라 m_BuildAddressablesWithPlayerBuild는 DoNotBuildWithPlayer(2)여야 합니다.");
    }
}
