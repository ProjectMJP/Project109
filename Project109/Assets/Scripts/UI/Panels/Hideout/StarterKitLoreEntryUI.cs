using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 은신처 무장 진열대 역사 보드에 표시되는 단일 무기 역사(Lore) 항목 UI 컴포넌트입니다.
/// 정적 프리팹(StarterKitLoreEntry.prefab)의 직렬화 슬롯에 데이터를 바인딩합니다.
/// </summary>
public class StarterKitLoreEntryUI : MonoBehaviour
{
    [SerializeField] private Image backgroundImage;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI bodyText;

    private static readonly Color UnlockedBgColor = new Color(0.17f, 0.20f, 0.28f, 0.95f);
    private static readonly Color LockedBgColor = new Color(0.10f, 0.11f, 0.15f, 0.90f);
    private static readonly Color UnlockedTitleColor = new Color(0.98f, 0.85f, 0.45f, 1f);
    private static readonly Color LockedTitleColor = new Color(0.62f, 0.66f, 0.74f, 1f);
    private static readonly Color UnlockedBodyColor = new Color(0.90f, 0.93f, 0.98f, 1f);
    private static readonly Color LockedBodyColor = new Color(0.58f, 0.62f, 0.68f, 1f);

    public void Setup(WeaponLoreEntry entry, bool isLoreUnlocked, int index)
    {
        if (entry == null)
        {
            return;
        }

        gameObject.name = $"LoreEntry_{index + 1}";

        if (backgroundImage != null)
        {
            backgroundImage.color = isLoreUnlocked ? UnlockedBgColor : LockedBgColor;
        }

        if (titleText != null)
        {
            titleText.text = isLoreUnlocked
                ? entry.LocalizedTitle
                : $"{entry.LocalizedTitle} (잠금)";
            titleText.color = isLoreUnlocked ? UnlockedTitleColor : LockedTitleColor;
        }

        if (bodyText != null)
        {
            bodyText.text = isLoreUnlocked
                ? entry.LocalizedDescription
                : (!string.IsNullOrEmpty(entry.LocalizedUnlockHint)
                    ? $"해금 조건: {entry.LocalizedUnlockHint}"
                    : "해금 조건을 달성하면 열람할 수 있습니다.");
            bodyText.color = isLoreUnlocked ? UnlockedBodyColor : LockedBodyColor;
        }
    }
}
