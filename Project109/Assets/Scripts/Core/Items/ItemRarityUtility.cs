using System;

namespace GameItem.Types
{
    /// <summary>
    /// 공용 3단계 희귀도(ItemRarity: Common / Rare / Unique)의 다국어 표시명 조회 유틸리티입니다.
    /// [L0] Core가 [L1] Data(LocalizationManager)를 역참조하지 않도록 의존성 역전 콜백을 사용합니다.
    /// </summary>
    public static class ItemRarityUtility
    {
        private static Func<string, string, string> _localizationResolver;

        /// <summary>
        /// [L1] Data(LocalizationManager)에서 호출하여 "rarity.&lt;tier&gt;.name" 다국어 조회 콜백을 바인딩합니다.
        /// </summary>
        public static void SetLocalizationResolver(Func<string, string, string> resolver)
        {
            _localizationResolver = resolver;
        }

        /// <summary>
        /// 지정한 희귀도의 다국어 표시명("일반" / "희귀" / "유니크")을 반환합니다.
        /// </summary>
        public static string GetDisplayName(ItemRarity rarity)
        {
            string key;
            string fallback;
            switch (rarity)
            {
                case ItemRarity.Rare:
                    key = "rarity.Rare.name";
                    fallback = "희귀";
                    break;
                case ItemRarity.Unique:
                    key = "rarity.Unique.name";
                    fallback = "유니크";
                    break;
                case ItemRarity.Common:
                default:
                    key = "rarity.Common.name";
                    fallback = "일반";
                    break;
            }

            return _localizationResolver != null ? _localizationResolver(key, fallback) : fallback;
        }
    }
}
