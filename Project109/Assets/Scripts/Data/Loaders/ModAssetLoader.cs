using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using XLua;

/// <summary>
/// 모딩 데이터 스키마(CardData, EffectData, RelicData, NPCUnitData 등)에서 공통으로 사용하는
/// 외부 아이콘 스프라이트 및 XLua 프로토타입 테이블 로딩/검증 유틸리티입니다.
/// </summary>
public static class ModAssetLoader
{
    private readonly struct CachedRuntimeIcon
    {
        public readonly Sprite Sprite;
        public readonly Texture2D Texture;

        public CachedRuntimeIcon(Sprite sprite, Texture2D texture)
        {
            Sprite = sprite;
            Texture = texture;
        }
    }

    private static readonly StringComparer _pathComparer =
        Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly Dictionary<string, CachedRuntimeIcon> _runtimeIconCache =
        new Dictionary<string, CachedRuntimeIcon>(_pathComparer);
    private static bool _quittingHooked;

    /// <summary>
    /// 현재 ModAssetLoader가 캐싱·추적 중인 런타임 로드 아이콘 수입니다.
    /// </summary>
    public static int CachedRuntimeIconCount => _runtimeIconCache.Count;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        ReleaseRuntimeIcons();
        _quittingHooked = false;
        EnsureQuittingHooked();
    }

    /// <summary>
    /// ModAssetLoader를 통해 디스크에서 로드·공유된 모든 런타임 아이콘 Sprite 및 Texture2D 네이티브 리소스를 일괄 파괴합니다.
    /// (AssetCacheManager가 소유한 Addressables 스프라이트는 추적 대상이 아니므로 영향을 받지 않습니다.)
    /// </summary>
    public static void ReleaseRuntimeIcons()
    {
        if (_runtimeIconCache.Count == 0)
        {
            return;
        }

        foreach (CachedRuntimeIcon entry in _runtimeIconCache.Values)
        {
            ImageLoader.DestroySpriteAndTexture(entry.Sprite, entry.Texture);
        }

        _runtimeIconCache.Clear();
    }

    /// <summary>
    /// 지정된 절대 경로의 이미지 파일을 로드하여 Sprite로 반환합니다.
    /// 동일 경로 요청은 기존에 디코딩된 Sprite/Texture2D를 공유하여 중복 디코딩과 누수를 방지하며,
    /// 모든 런타임 로드 리소스는 ReleaseRuntimeIcons/재로드/종료 시 일괄 해제됩니다.
    /// </summary>
    public static bool TryLoadIconFromPath(
        string absolutePath,
        int maxPixelSize,
        out Sprite loadedSprite)
    {
        loadedSprite = null;
        if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
        {
            return false;
        }

        string normalizedPath = NormalizePathKey(absolutePath);
        if (_runtimeIconCache.TryGetValue(normalizedPath, out CachedRuntimeIcon cached))
        {
            if (cached.Sprite != null && cached.Texture != null)
            {
                loadedSprite = cached.Sprite;
                return true;
            }

            // 외부에서 부분 파괴된 잔여 리소스가 남아있으면 정리 후 재로드
            ImageLoader.DestroySpriteAndTexture(cached.Sprite, cached.Texture);
            _runtimeIconCache.Remove(normalizedPath);
        }

        Sprite sprite = ImageLoader.LoadCustomSprite(normalizedPath, maxPixelSize);
        if (sprite == null)
        {
            return false;
        }

        EnsureQuittingHooked();
        _runtimeIconCache[normalizedPath] = new CachedRuntimeIcon(sprite, sprite.texture);
        loadedSprite = sprite;
        return true;
    }

    /// <summary>
    /// 지정된 모드 폴더 하위에서 아이템 ID와 일치하는 아이콘 이미지를 로드하고,
    /// 없을 경우 Default.png 폴백 로드를 시도합니다.
    /// </summary>
    public static bool TryLoadIconWithFallback(
        string modDirectory,
        string categoryFolder,
        string itemId,
        int maxPixelSize,
        out Sprite loadedSprite)
    {
        loadedSprite = null;
        if (string.IsNullOrEmpty(modDirectory) || string.IsNullOrEmpty(itemId))
        {
            return false;
        }

        string expectedImagePath = Path.Combine(modDirectory, "Icons", categoryFolder, itemId + ".png");
        if (File.Exists(expectedImagePath))
        {
            return TryLoadIconFromPath(expectedImagePath, maxPixelSize, out loadedSprite);
        }

        string defaultImagePath = Path.Combine(modDirectory, "Icons", categoryFolder, "Default.png");
        if (File.Exists(defaultImagePath))
        {
            return TryLoadIconFromPath(defaultImagePath, maxPixelSize, out loadedSprite);
        }

        Debug.LogWarning($"[{categoryFolder}: {itemId}] 전용 아이콘 및 기본 아이콘(Default.png)을 찾을 수 없지만 실행을 계속합니다.");
        return false;
    }

    private static string NormalizePathKey(string absolutePath)
    {
        try
        {
            return Path.GetFullPath(absolutePath);
        }
        catch (Exception)
        {
            return absolutePath;
        }
    }

    private static void EnsureQuittingHooked()
    {
        if (_quittingHooked) return;
        Application.quitting -= ReleaseRuntimeIcons;
        Application.quitting += ReleaseRuntimeIcons;
        _quittingHooked = true;
    }

    /// <summary>
    /// 지정된 경로의 Lua 스크립트를 주입된 LuaEnv에서 실행하여 프로토타입 LuaTable을 획득하고,
    /// 전역 네임스페이스 오염을 방지하기 위해 임시 전역 변수를 정리합니다.
    /// </summary>
    public static bool TryLoadLuaPrototype(
        string scriptPath,
        string itemId,
        string logContext,
        string[] fallbackGlobalKeys,
        string requiredFunctionWarningName,
        LuaEnv env,
        out LuaTable prototype)
    {
        prototype = null;

        if (string.IsNullOrEmpty(scriptPath) || !File.Exists(scriptPath))
        {
            Debug.LogError($"[{logContext}: {itemId}] 연동할 루아 스크립트 파일을 찾을 수 없습니다: {scriptPath}");
            return false;
        }

        if (env == null || env.rawL == IntPtr.Zero)
        {
            Debug.LogError($"[{logContext}: {itemId}] 주입된 LuaEnv가 유효하지 않습니다.");
            return false;
        }

        try
        {
            byte[] scriptBytes = File.ReadAllBytes(scriptPath);
            object[] results = env.DoString(scriptBytes, itemId);

            if (results != null && results.Length > 0)
            {
                prototype = results[0] as LuaTable;
            }

            // return이 누락되었을 경우를 대비하여 전역 환경에서 폴백 변수 검색
            if (prototype == null && fallbackGlobalKeys != null)
            {
                for (int i = 0; i < fallbackGlobalKeys.Length; i++)
                {
                    string key = fallbackGlobalKeys[i];
                    if (!string.IsNullOrEmpty(key))
                    {
                        prototype = env.Global.Get<LuaTable>(key);
                        if (prototype != null) break;
                    }
                }
            }

            if (prototype == null)
            {
                prototype = env.Global.Get<LuaTable>(itemId);
            }

            // 글로벌 오염 방지를 위해 임시 등록 변수 해제
            if (fallbackGlobalKeys != null)
            {
                for (int i = 0; i < fallbackGlobalKeys.Length; i++)
                {
                    string key = fallbackGlobalKeys[i];
                    if (!string.IsNullOrEmpty(key))
                    {
                        env.Global.Set<string, object>(key, null);
                    }
                }
            }
            env.Global.Set<string, object>(itemId, null);

            if (prototype == null)
            {
                Debug.LogError($"[{logContext}: {itemId}] 루아 파일 로드 실패: 테이블 형식이 아닙니다.");
                return false;
            }

            if (!string.IsNullOrEmpty(requiredFunctionWarningName))
            {
                var reqFunc = prototype.Get<LuaFunction>(requiredFunctionWarningName);
                if (reqFunc == null)
                {
                    Debug.LogWarning($"[{logContext}: {itemId}] 경고: 필수 함수 '{requiredFunctionWarningName}'이 누락되었습니다. 게임 내에서 정상 작동하지 않을 수 있습니다.");
                }
                else
                {
                    reqFunc.Dispose();
                }
            }

            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"[{logContext}: {itemId}] 루아 구문 오류:\n{e.Message}");
            return false;
        }
    }
}

