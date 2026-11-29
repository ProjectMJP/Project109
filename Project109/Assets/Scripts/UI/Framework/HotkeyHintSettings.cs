using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 전투 UI(손패 카드 1~9, 이동 모드 Q, 턴 종료 E)의 단축키 배지 표시 설정과
/// 좌상단 배지 스타일·생성을 통합 관리하는 설정 클래스입니다.
/// </summary>
public static class HotkeyHintSettings
{
    public const string PREF_SHOW_HOTKEY_HINTS = "Settings_ShowHotkeyHints";

    public static readonly Vector2 BadgeSize = new Vector2(26f, 22f);
    public static readonly Color BadgeBackgroundColor = new Color(0.08f, 0.10f, 0.15f, 0.88f);
    public static readonly Color BadgeTextColor = Color.white;
    public const float BadgeFontSize = 14f;
    public static readonly Vector2 ButtonTopLeftBadgeOffset = new Vector2(-6f, 8f);
    public static readonly Vector2 CardHotkeyBadgeAnchor = new Vector2(0f, 1f);
    public static readonly Vector2 CardHotkeyBadgePivot = new Vector2(0f, 1f);
    public static readonly Vector2 CardCostCornerBadgeOffset = new Vector2(-17f, 13f);
    public static readonly Vector2 CardFallbackTopLeftBadgeOffset = ButtonTopLeftBadgeOffset;

    private static bool _showHotkeyHints = true;
    private static bool _isInitialized = false;

    public static event Action<bool> OnShowHotkeyHintsChanged;

    public static bool ShowHotkeyHints
    {
        get
        {
            EnsureLoaded();
            return _showHotkeyHints;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _showHotkeyHints = true;
        _isInitialized = false;
        OnShowHotkeyHintsChanged = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void ReloadFromPrefs()
    {
        bool previous = _showHotkeyHints;
        bool hadInit = _isInitialized;
        _showHotkeyHints = PlayerPrefs.GetInt(PREF_SHOW_HOTKEY_HINTS, 1) == 1;
        _isInitialized = true;

        if (hadInit && previous != _showHotkeyHints)
        {
            OnShowHotkeyHintsChanged?.Invoke(_showHotkeyHints);
        }
    }

    public static void SetShowHotkeyHints(bool enabled, bool savePrefs = true)
    {
        EnsureLoaded();

        if (savePrefs)
        {
            PlayerPrefs.SetInt(PREF_SHOW_HOTKEY_HINTS, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        if (_showHotkeyHints == enabled)
        {
            return;
        }

        _showHotkeyHints = enabled;
        OnShowHotkeyHintsChanged?.Invoke(_showHotkeyHints);
    }

    /// <summary>
    /// 손패 카드 단축키 배지(1~9)를 코스트(StaminaBackground) 좌상단 모서리에 살짝 걸치도록 앵커·피벗·오프셋을 배치합니다.
    /// 코스트 박스가 없는 폴백 카드에서는 카드 좌상단 기준으로 배치합니다.
    /// </summary>
    public static void ApplyCardHotkeyBadgeLayout(RectTransform badgeRect, RectTransform staminaBackgroundRect)
    {
        if (badgeRect == null)
        {
            return;
        }

        badgeRect.anchorMin = CardHotkeyBadgeAnchor;
        badgeRect.anchorMax = CardHotkeyBadgeAnchor;
        badgeRect.pivot = CardHotkeyBadgePivot;
        badgeRect.sizeDelta = BadgeSize;

        if (staminaBackgroundRect != null)
        {
            Vector2 costTopLeft = new Vector2(
                staminaBackgroundRect.anchoredPosition.x - staminaBackgroundRect.sizeDelta.x * staminaBackgroundRect.pivot.x,
                staminaBackgroundRect.anchoredPosition.y + staminaBackgroundRect.sizeDelta.y * (1f - staminaBackgroundRect.pivot.y));
            badgeRect.anchoredPosition = costTopLeft + CardCostCornerBadgeOffset;
        }
        else
        {
            badgeRect.anchoredPosition = CardFallbackTopLeftBadgeOffset;
        }
    }

    private static void EnsureLoaded()
    {
        if (!_isInitialized)
        {
            _showHotkeyHints = PlayerPrefs.GetInt(PREF_SHOW_HOTKEY_HINTS, 1) == 1;
            _isInitialized = true;
        }
    }
}
