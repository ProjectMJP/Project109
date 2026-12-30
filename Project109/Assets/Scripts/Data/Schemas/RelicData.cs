using System.Collections.Generic;
using System.IO;
using GameItem.Types;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;

public class RelicData : IModAssetResolver, IIdentifiable
{
    private static readonly string[] _luaFallbackGlobals = { "relic" };

    // relicName이 고유 식별자(ID) 역할을 겸합니다.
    public string relicName { get; set; }

    public string ID => relicName;

    public string displayName { get; set; }

    [YamlIgnore]
    public string LocalizedName => LocalizationManager.GetOrDefault($"{ID}.name", !string.IsNullOrEmpty(displayName) ? displayName : relicName);

    [YamlIgnore]
    public string LocalizedDescription => LocalizationManager.GetOrDefault($"{ID}.desc", description);

    [YamlIgnore]
    public string LocalizedFlavorText => LocalizationManager.GetOrDefault($"{ID}.flavor", flavorText);

    // 등장 가능한 무기군 키 목록 (비어있거나 "Common" 포함 시 공용 유물, 유저 모드는 "modId:weaponClass" 허용)
    public List<string> weaponClasses { get; set; } = new List<string>();

    public const int DefaultCommonGoldValue = 150;
    public const int DefaultRareGoldValue = 250;
    public const int DefaultUniqueGoldValue = 300;
    public const int DefaultBossOnlyGoldValue = 400;

    public ItemRarity rarity { get; set; }
    public ItemObtainSource obtainSource { get; set; } = ItemObtainSource.Standard;

    /// <summary>
    /// 유물 등급(Rarity) 및 획득처(ObtainSource)에 따른 기본 골드 가치입니다.
    /// </summary>
    [YamlIgnore]
    public int BaseGoldValue => GetBaseGoldValue(rarity, obtainSource);

    /// <summary>
    /// 유물 등급 및 획득처별 기준 골드 가치를 반환합니다.
    /// </summary>
    public static int GetBaseGoldValue(ItemRarity rarity, ItemObtainSource obtainSource = ItemObtainSource.Standard)
    {
        if (obtainSource == ItemObtainSource.Starter)
        {
            return 0;
        }

        if (obtainSource == ItemObtainSource.BossOnly)
        {
            return DefaultBossOnlyGoldValue;
        }

        return rarity switch
        {
            ItemRarity.Common => DefaultCommonGoldValue,
            ItemRarity.Rare => DefaultRareGoldValue,
            ItemRarity.Unique => DefaultUniqueGoldValue,
            _ => DefaultCommonGoldValue
        };
    }

    // 업그레이드 시 변환될 유물의 ID (null이거나 비어있으면 업그레이드 불가)
    public string upgradedRelicId { get; set; }

    // 효과에 대한 기계적 설명 (예: "매 턴 시작 시 힘 +1")
    // {placeholder} 문법으로 동적 수치 표현 가능 (예: "공격력 {damage}만큼 피해")
    public string description { get; set; }

    // 분위기/세계관 텍스트. 효과 설명과 분리된 풍미 문구입니다.
    public string flavorText { get; set; }

    /// <summary>
    /// 플레이어의 무기군 키에 이 유물이 등장할 수 있는지 체크합니다.
    /// </summary>
    public bool CanAppearForWeaponClass(string targetWeaponClass, bool includeCommon = true)
    {
        return WeaponClassRegistry.MatchesWeaponClass(weaponClasses, targetWeaponClass, includeCommon);
    }

    [YamlIgnore]
    public Sprite iconSprite { get; set; }

    [YamlIgnore]
    public LuaTable luaPrototype { get; set; }

    /// <summary>
    /// 프로토타입 LuaTable 네이티브 참조를 안전하게 해제합니다.
    /// </summary>
    public void DisposeLuaResources(bool canDisposeLuaNative = true)
    {
        if (luaPrototype != null)
        {
            if (canDisposeLuaNative)
            {
                luaPrototype.Dispose();
            }
            luaPrototype = null;
        }
    }

    public bool ResolveAndValidate(string modDirectory, LuaEnv luaEnv = null)
    {
        // 1. 아이콘 스프라이트 링크 (Default.png 폴백 지원)
        ModAssetLoader.TryLoadIconWithFallback(modDirectory, "Relics", relicName, 128, out Sprite sprite);
        this.iconSprite = sprite;

        // 2. 루아 스크립트 검증 및 사전 로딩 (relicName으로 경로 자동 추론)
        string expectedScriptPath = Path.Combine(modDirectory, "Scripts", "Relics", relicName + ".lua");
        if (ModAssetLoader.TryLoadLuaPrototype(expectedScriptPath, relicName, "RelicData", _luaFallbackGlobals, "OnInit", luaEnv, out LuaTable proto))
        {
            this.luaPrototype = proto;
            return true;
        }

        return false;
    }
}
