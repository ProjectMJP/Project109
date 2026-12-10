using GameItem.Types;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 일시정지 메뉴의 유물 도감 그리드에 표시되는 단일 유물 항목 UI 컴포넌트입니다.
/// 정적 프리팹(RelicCompendiumItem.prefab)의 직렬화 슬롯에 데이터를 바인딩합니다.
/// </summary>
public class RelicCompendiumItemUI : MonoBehaviour
{
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Image rarityAccentImage;
    [SerializeField] private Image iconImage;
    [SerializeField] private Image rarityBadgeImage;
    [SerializeField] private TextMeshProUGUI rarityBadgeText;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI descriptionText;

    private static readonly Color DefaultMissingIconColor = new Color(0.35f, 0.35f, 0.42f, 0.8f);

    public void Setup(RelicData relicData)
    {
        if (relicData == null)
        {
            return;
        }

        gameObject.name = $"Relic_{relicData.relicName}";
        Color rarityColor = GetRelicRarityColor(relicData.rarity);

        if (rarityAccentImage != null)
        {
            rarityAccentImage.color = rarityColor;
        }

        if (iconImage != null)
        {
            if (relicData.iconSprite != null)
            {
                iconImage.sprite = relicData.iconSprite;
                iconImage.color = Color.white;
            }
            else
            {
                iconImage.sprite = null;
                iconImage.color = DefaultMissingIconColor;
            }
        }

        if (rarityBadgeImage != null)
        {
            rarityBadgeImage.color = new Color(rarityColor.r * 0.36f, rarityColor.g * 0.36f, rarityColor.b * 0.36f, 0.95f);
        }

        if (rarityBadgeText != null)
        {
            rarityBadgeText.text = GetRelicRarityBadgeLabel(relicData.rarity);
            rarityBadgeText.color = Color.Lerp(rarityColor, Color.white, 0.35f);
        }

        if (nameText != null)
        {
            string title = !string.IsNullOrEmpty(relicData.LocalizedName) ? relicData.LocalizedName : relicData.relicName;
            nameText.text = title;
        }

        if (descriptionText != null)
        {
            string desc = !string.IsNullOrEmpty(relicData.LocalizedDescription) ? relicData.LocalizedDescription : string.Empty;
            descriptionText.text = desc;
        }
    }

    public static Color GetRelicRarityColor(RelicRarity rarity)
    {
        switch (rarity)
        {
            case RelicRarity.Starter:
                return new Color(0.28f, 0.78f, 0.56f, 1f);
            case RelicRarity.Rare:
                return new Color(0.28f, 0.62f, 0.96f, 1f);
            case RelicRarity.Legendary:
                return new Color(0.72f, 0.42f, 0.94f, 1f);
            case RelicRarity.Boss:
                return new Color(0.95f, 0.56f, 0.22f, 1f);
            case RelicRarity.Event:
                return new Color(0.52f, 0.68f, 0.86f, 1f);
            default:
                return new Color(0.55f, 0.62f, 0.72f, 1f);
        }
    }

    public static string GetRelicRarityBadgeLabel(RelicRarity rarity)
    {
        switch (rarity)
        {
            case RelicRarity.Starter:
                return "Starter";
            case RelicRarity.Rare:
                return "Rare";
            case RelicRarity.Legendary:
                return "Legendary";
            case RelicRarity.Boss:
                return "Boss";
            case RelicRarity.Event:
                return "Event";
            default:
                return "Common";
        }
    }
}
