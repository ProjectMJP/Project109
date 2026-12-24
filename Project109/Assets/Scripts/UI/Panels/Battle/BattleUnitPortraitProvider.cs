using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 전투 UI(BattleTimelineSlotUI, BattleSideUnitCardUI)에서 공통으로 사용하는
/// 유닛 표시 이름 해석, 초상화 에셋 조회, 프로시저럴 폴백 엠블럼 캐싱 및 명시적 텍스처 해제를 담당합니다.
/// </summary>
public static class BattleUnitPortraitProvider
{
    private const int FallbackEmblemSize = 32;

    private static readonly System.Collections.Generic.Dictionary<string, string> _portraitKeyCache
        = new System.Collections.Generic.Dictionary<string, string>(32, System.StringComparer.Ordinal);
    private static readonly System.Collections.Generic.Dictionary<string, string> _cleanNameCache
        = new System.Collections.Generic.Dictionary<string, string>(32, System.StringComparer.Ordinal);

    private static Texture2D _playerEmblemTexture;
    private static Sprite _playerEmblemSprite;
    private static Texture2D _enemyEmblemTexture;
    private static Sprite _enemyEmblemSprite;
    private static bool _quittingHooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticCaches()
    {
        _portraitKeyCache.Clear();
        _cleanNameCache.Clear();
        ReleaseProceduralEmblems();
    }

    /// <summary>
    /// 전투원 컨트롤러 및 캐릭터 정보로부터 UI 표시용 이름을 해석합니다.
    /// </summary>
    public static string ResolveDisplayName(ICharacterController controller, Character character)
    {
        if (controller is NPCUnitController npc && npc.unitData != null)
        {
            if (!string.IsNullOrEmpty(npc.unitData.LocalizedName))
            {
                return npc.unitData.LocalizedName;
            }
            if (!string.IsNullOrEmpty(npc.unitData.unitId))
            {
                return npc.unitData.unitId;
            }
        }

        if (character != null)
        {
            if (character.faction == CharacterFaction.Player)
            {
                return "플레이어";
            }

            string rawName = character.name;
            if (!string.IsNullOrEmpty(rawName))
            {
                if (rawName.IndexOf("(Clone)", System.StringComparison.Ordinal) < 0)
                {
                    return rawName;
                }
                if (_cleanNameCache.TryGetValue(rawName, out string cachedClean))
                {
                    return cachedClean;
                }
                string cleaned = rawName.Replace("(Clone)", string.Empty).Trim();
                _cleanNameCache[rawName] = cleaned;
                return cleaned;
            }
        }

        return "유닛";
    }

    /// <summary>
    /// 대상 Image에 전투원 초상화 스프라이트(미등록 시 진영별 폴백 엠블럼)와 틴트 색상을 적용합니다.
    /// </summary>
    public static void ApplyPortraitVisual(
        Image portraitImage,
        ICharacterController controller,
        Character character,
        bool isPlayerTeam,
        Color fallbackTint)
    {
        if (portraitImage == null) return;

        Sprite resolvedPortrait = TryResolvePortraitSprite(controller, character);
        if (resolvedPortrait != null)
        {
            portraitImage.sprite = resolvedPortrait;
            portraitImage.color = Color.white;
        }
        else
        {
            portraitImage.sprite = GetOrCreateFallbackEmblem(isPlayerTeam);
            portraitImage.color = fallbackTint;
        }
    }

    /// <summary>
    /// AssetCacheManager에서 전투원 초상화 스프라이트를 조회합니다.
    /// </summary>
    public static Sprite TryResolvePortraitSprite(ICharacterController controller, Character character)
    {
        if (AssetCacheManager.instance == null)
        {
            return null;
        }

        Sprite resolvedPortrait = null;
        if (controller is NPCUnitController npc && npc.unitData != null && !string.IsNullOrEmpty(npc.unitData.unitId))
        {
            string unitId = npc.unitData.unitId;
            if (!_portraitKeyCache.TryGetValue(unitId, out string portraitKey))
            {
                portraitKey = "Portrait_" + unitId;
                _portraitKeyCache[unitId] = portraitKey;
            }
            if (!AssetCacheManager.instance.TryGetTexture(portraitKey, out resolvedPortrait))
            {
                AssetCacheManager.instance.TryGetTexture(unitId, out resolvedPortrait);
            }
        }
        else if (character != null && character.faction == CharacterFaction.Player)
        {
            AssetCacheManager.instance.TryGetTexture("Portrait_Player", out resolvedPortrait);
        }

        return resolvedPortrait;
    }

    /// <summary>
    /// 진영별 프로시저럴 폴백 엠블럼 스프라이트를 지연 생성하여 반환합니다.
    /// </summary>
    public static Sprite GetOrCreateFallbackEmblem(bool isPlayerTeam)
    {
        EnsureQuittingHooked();

        if (isPlayerTeam)
        {
            if (_playerEmblemSprite == null || _playerEmblemTexture == null)
            {
                DestroyUnityObject(ref _playerEmblemSprite);
                DestroyUnityObject(ref _playerEmblemTexture);
                _playerEmblemSprite = CreateEmblemSprite(isPlayer: true, out _playerEmblemTexture);
            }
            return _playerEmblemSprite;
        }

        if (_enemyEmblemSprite == null || _enemyEmblemTexture == null)
        {
            DestroyUnityObject(ref _enemyEmblemSprite);
            DestroyUnityObject(ref _enemyEmblemTexture);
            _enemyEmblemSprite = CreateEmblemSprite(isPlayer: false, out _enemyEmblemTexture);
        }
        return _enemyEmblemSprite;
    }

    /// <summary>
    /// 캐시된 프로시저럴 엠블럼 Sprite와 Texture2D 네이티브 리소스를 명시적으로 해제합니다.
    /// </summary>
    public static void ReleaseProceduralEmblems()
    {
        _portraitKeyCache.Clear();
        _cleanNameCache.Clear();
        DestroyUnityObject(ref _playerEmblemSprite);
        DestroyUnityObject(ref _playerEmblemTexture);
        DestroyUnityObject(ref _enemyEmblemSprite);
        DestroyUnityObject(ref _enemyEmblemTexture);
    }

    private static void EnsureQuittingHooked()
    {
        if (_quittingHooked) return;
        Application.quitting -= ReleaseProceduralEmblems;
        Application.quitting += ReleaseProceduralEmblems;
        _quittingHooked = true;
    }

    private static void DestroyUnityObject<T>(ref T obj) where T : UnityEngine.Object
    {
        if (obj == null) return;
        if (Application.isPlaying)
        {
            UnityEngine.Object.Destroy(obj);
        }
        else
        {
            UnityEngine.Object.DestroyImmediate(obj);
        }
        obj = null;
    }

    private static Sprite CreateEmblemSprite(bool isPlayer, out Texture2D texture)
    {
        bool[] mask = new bool[FallbackEmblemSize * FallbackEmblemSize];
        for (int y = 0; y < FallbackEmblemSize; y++)
        {
            for (int x = 0; x < FallbackEmblemSize; x++)
            {
                float dx = x - 15.5f;
                if (isPlayer)
                {
                    // 아군 방패/투구 문양 실루엣
                    bool head = (dx * dx + (y - 20f) * (y - 20f)) <= 34f;
                    bool shoulders = y >= 5 && y <= 14 && Mathf.Abs(dx) <= (9.5f - (14f - y) * 0.2f);
                    mask[y * FallbackEmblemSize + x] = head || shoulders;
                }
                else
                {
                    // 적군 해골/뿔 문양 실루엣
                    bool cranium = (dx * dx + (y - 18f) * (y - 18f)) <= 46f;
                    bool jaw = y >= 6 && y <= 13 && Mathf.Abs(dx) <= 4.5f;
                    bool leftHorn = y >= 21 && y <= 27 && Mathf.Abs(x - (10f - (y - 21f) * 0.5f)) <= 1.4f;
                    bool rightHorn = y >= 21 && y <= 27 && Mathf.Abs(x - (21f + (y - 21f) * 0.5f)) <= 1.4f;
                    mask[y * FallbackEmblemSize + x] = cranium || jaw || leftHorn || rightHorn;
                }
            }
        }

        Color[] pixels = new Color[FallbackEmblemSize * FallbackEmblemSize];
        Color outline = new Color(0.08f, 0.09f, 0.12f, 0.9f);
        for (int y = 0; y < FallbackEmblemSize; y++)
        {
            for (int x = 0; x < FallbackEmblemSize; x++)
            {
                int idx = y * FallbackEmblemSize + x;
                if (mask[idx])
                {
                    pixels[idx] = Color.white;
                }
                else if (HasNeighbor(mask, x, y))
                {
                    pixels[idx] = outline;
                }
                else
                {
                    pixels[idx] = Color.clear;
                }
            }
        }

        texture = new Texture2D(FallbackEmblemSize, FallbackEmblemSize, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
            name = isPlayer ? "BattleUnitEmblem_Player" : "BattleUnitEmblem_Enemy"
        };
        texture.SetPixels(pixels);
        texture.Apply(false, true);

        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, FallbackEmblemSize, FallbackEmblemSize), new Vector2(0.5f, 0.5f), 100f);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        sprite.name = texture.name;
        return sprite;
    }

    private static bool HasNeighbor(bool[] mask, int x, int y)
    {
        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                if (ox == 0 && oy == 0) continue;
                int nx = x + ox;
                int ny = y + oy;
                if (nx >= 0 && nx < FallbackEmblemSize && ny >= 0 && ny < FallbackEmblemSize)
                {
                    if (mask[ny * FallbackEmblemSize + nx])
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }
}
