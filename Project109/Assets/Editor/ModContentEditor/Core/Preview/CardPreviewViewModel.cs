using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using GameItem.Types;

namespace Project109.ModContentEditor.Core.Preview
{
    /// <summary>
    /// 모드 에디터의 경량 모의 카드(CardPreviewElement) 표시용 순수 C# 뷰모델입니다.
    /// UnityEditor 및 L3 Managers에 의존하지 않습니다.
    /// </summary>
    public sealed class CardPreviewViewModel
    {
        public string CardId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string CostText { get; set; } = "0";
        public string CardType { get; set; } = "Attack";
        public string CardTypeLabel { get; set; } = "공격";
        public bool ShowPlayerOnlyMetadata { get; set; } = true;
        public CardRarity Rarity { get; set; } = CardRarity.Common;
        public string RarityLabel { get; set; } = string.Empty;
        public string WeaponClassSummary { get; set; } = string.Empty;
        public string RangeSummary { get; set; } = string.Empty;
        public string DescriptionPreview { get; set; } = string.Empty;
        public List<string> Tags { get; set; } = new List<string>();
        public string IconPath { get; set; } = string.Empty;
        public bool IsFallbackIcon { get; set; } = true;
        public bool HasCustomIcon => !IsFallbackIcon && !string.IsNullOrEmpty(IconPath);
        public string AccentColorHex { get; set; } = "#8E9BB2";
        public string RarityColorHex { get; set; } = "#A8B3C7";
    }

    /// <summary>
    /// CardData와 아이콘 해결 결과를 바탕으로 CardPreviewViewModel을 생성하는 순수 빌더입니다.
    /// </summary>
    public static class CardPreviewBuilder
    {
        private static readonly Regex ValueTokenRegex =
            new Regex(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

        private static readonly Regex RichTokenRegex =
            new Regex(@"\[(effect|keyword|cardtag)\.([^\]]+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static CardPreviewViewModel Build(
            CardData card,
            bool isPlayerCardTab,
            string iconPath = null,
            bool isFallbackIcon = true)
        {
            var vm = new CardPreviewViewModel
            {
                ShowPlayerOnlyMetadata = isPlayerCardTab,
                IconPath = iconPath ?? string.Empty,
                IsFallbackIcon = isFallbackIcon
            };

            if (card == null)
            {
                vm.Title = "(카드 없음)";
                vm.DescriptionPreview = string.Empty;
                return vm;
            }

            vm.CardId = card.cardName ?? string.Empty;
            vm.Title = !string.IsNullOrWhiteSpace(card.displayName) ? card.displayName.Trim() : vm.CardId;
            if (string.IsNullOrEmpty(vm.Title))
            {
                vm.Title = "(이름 없음)";
            }

            vm.CostText = card.stamina.ToString(CultureInfo.InvariantCulture);
            vm.CardType = string.IsNullOrWhiteSpace(card.cardType) ? "Attack" : card.cardType.Trim();
            vm.CardTypeLabel = GetCardTypeLabel(vm.CardType);
            vm.AccentColorHex = GetCardTypeAccentHex(vm.CardType);

            if (isPlayerCardTab)
            {
                vm.Rarity = Enum.IsDefined(typeof(CardRarity), card.rarity) ? card.rarity : CardRarity.Common;
                vm.RarityLabel = GetRarityLabel(vm.Rarity);
                vm.RarityColorHex = GetRarityColorHex(vm.Rarity);
                vm.WeaponClassSummary = BuildWeaponClassSummary(card.weaponClasses);
            }
            else
            {
                vm.Rarity = card.rarity;
                vm.RarityLabel = string.Empty;
                vm.RarityColorHex = "#6B7894";
                vm.WeaponClassSummary = string.Empty;
            }

            if (CardRangeSummaryFormatter.HasUnplayableDefaultTag(card))
            {
                vm.RangeSummary = "사용 불가";
            }
            else if (CardRangeSummaryFormatter.TryFormat(card, out _, out string rangeBody))
            {
                vm.RangeSummary = rangeBody;
            }
            else
            {
                vm.RangeSummary = string.Empty;
            }

            vm.DescriptionPreview = FormatDescriptionPreview(card.description, card.baseValues);

            if (card.defaultTags != null)
            {
                for (int i = 0; i < card.defaultTags.Count; i++)
                {
                    string tag = card.defaultTags[i];
                    if (!string.IsNullOrWhiteSpace(tag))
                    {
                        vm.Tags.Add(tag.Trim());
                    }
                }
            }

            return vm;
        }

        /// <summary>
        /// 설명 템플릿의 {baseValues키} 토큰을 실제 수치로 치환하고, 리치 토큰을 가독성 높은 텍스트로 변환합니다.
        /// </summary>
        public static string FormatDescriptionPreview(
            string descriptionTemplate,
            IReadOnlyDictionary<string, float> baseValues)
        {
            if (string.IsNullOrEmpty(descriptionTemplate))
            {
                return string.Empty;
            }

            string resolved = ValueTokenRegex.Replace(descriptionTemplate, match =>
            {
                string key = match.Groups[1].Value;
                if (baseValues != null && baseValues.TryGetValue(key, out float val))
                {
                    return FormatStatValue(val);
                }
                return match.Value;
            });

            resolved = RichTokenRegex.Replace(resolved, match =>
            {
                string kind = match.Groups[1].Value.ToLowerInvariant();
                string tokenId = match.Groups[2].Value.Trim();
                if (kind == "cardtag")
                {
                    return GetCardTagLabel(tokenId);
                }
                return tokenId;
            });

            return resolved;
        }

        public static string BuildWeaponClassSummary(IReadOnlyList<string> weaponClasses)
        {
            if (weaponClasses == null || weaponClasses.Count == 0)
            {
                return WeaponClassRegistry.GetDisplayName(WeaponClassRegistry.CommonKey);
            }

            var labels = new List<string>(weaponClasses.Count);
            for (int i = 0; i < weaponClasses.Count; i++)
            {
                string label = WeaponClassRegistry.GetDisplayName(weaponClasses[i]);
                if (!string.IsNullOrEmpty(label) && !labels.Contains(label))
                {
                    labels.Add(label);
                }
            }

            return labels.Count > 0 ? string.Join(" · ", labels) : WeaponClassRegistry.GetDisplayName(WeaponClassRegistry.CommonKey);
        }

        public static string GetCardTypeLabel(string cardType)
        {
            if (string.IsNullOrWhiteSpace(cardType)) return "기타";
            switch (cardType.Trim().ToLowerInvariant())
            {
                case "attack": return "공격";
                case "skill": return "스킬";
                case "power": return "파워";
                case "curse": return "저주";
                case "status": return "상태";
                default: return cardType.Trim();
            }
        }

        public static string GetRarityLabel(CardRarity rarity)
        {
            switch (rarity)
            {
                case CardRarity.Common: return "일반";
                case CardRarity.Uncommon: return "고급";
                case CardRarity.Rare: return "희귀";
                case CardRarity.Unique: return "고유";
                default: return rarity.ToString();
            }
        }

        public static string GetCardTagLabel(string tagId)
        {
            if (string.IsNullOrEmpty(tagId)) return string.Empty;
            switch (tagId)
            {
                case "Preserve": return "보존";
                case "Echo": return "메아리";
                case "Exhaust": return "소멸";
                case "Ethereal": return "휘발";
                case "SingleUse": return "일회성";
                case "Finale": return "피날레";
                case "Unplayable": return "사용 불가";
                default: return tagId;
            }
        }

        public static string GetCardTypeAccentHex(string cardType)
        {
            if (string.IsNullOrWhiteSpace(cardType)) return "#8E9BB2";
            switch (cardType.Trim().ToLowerInvariant())
            {
                case "attack": return "#D65B5B";
                case "skill": return "#4A90D9";
                case "power": return "#B47CE6";
                case "curse": return "#6E5A7E";
                case "status": return "#7A879C";
                default: return "#8E9BB2";
            }
        }

        public static string GetRarityColorHex(CardRarity rarity)
        {
            switch (rarity)
            {
                case CardRarity.Common: return "#A8B3C7";
                case CardRarity.Uncommon: return "#5EC48F";
                case CardRarity.Rare: return "#5CA8FF";
                case CardRarity.Unique: return "#E5B85C";
                default: return "#A8B3C7";
            }
        }

        private static string FormatStatValue(float value)
        {
            float rounded = (float)Math.Round(value, 2);
            if (Math.Abs(rounded - Math.Round(rounded)) < 0.0001f)
            {
                return ((int)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture);
            }
            return rounded.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
