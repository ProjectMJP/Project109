using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 카드 강화 수행처(대장간/제단 등)별 선택지 수와 등급 등장 가중치를 정의하는 단일 프로필 스키마입니다.
/// 합계 1.0 실수 오차를 방지하기 위해 DropTableData와 동일하게 상대 가중치 기반으로 정규화합니다.
/// </summary>
[Serializable]
public class CardUpgradeRateProfileData
{
    public int choiceCount { get; set; } = 3;
    public float commonWeight { get; set; } = 65f;
    public float rareWeight { get; set; } = 25f;
    public float uniqueWeight { get; set; } = 10f;

    public int GetEffectiveChoiceCount(int fallback = 3)
    {
        return choiceCount > 0 ? choiceCount : fallback;
    }

    public bool TryResolveProbabilities(out float pCommon, out float pRare, out float pUnique)
    {
        float wCommon = Mathf.Max(0f, commonWeight);
        float wRare = Mathf.Max(0f, rareWeight);
        float wUnique = Mathf.Max(0f, uniqueWeight);
        float total = wCommon + wRare + wUnique;

        if (total <= 0.0001f)
        {
            pCommon = 0f;
            pRare = 0f;
            pUnique = 0f;
            return false;
        }

        pCommon = wCommon / total;
        pRare = wRare / total;
        pUnique = wUnique / total;
        return true;
    }

    public CardUpgradeRateProfileData Clone()
    {
        return new CardUpgradeRateProfileData
        {
            choiceCount = choiceCount,
            commonWeight = commonWeight,
            rareWeight = rareWeight,
            uniqueWeight = uniqueWeight
        };
    }
}

/// <summary>
/// YAML/Balance/card_upgrade_rates.yaml 파일에 대응하는 카드 강화 등급 등장 확률 테이블 스키마입니다.
/// Core 적재 후 유저 모드는 프로필 키(forge, altar 등) 단위로 선택적 오버라이드할 수 있습니다.
/// </summary>
[Serializable]
public class CardUpgradeRateTableData
{
    public const string ForgeProfileKey = "forge";
    public const string AltarProfileKey = "altar";

    public Dictionary<string, CardUpgradeRateProfileData> profiles { get; set; } =
        new Dictionary<string, CardUpgradeRateProfileData>(StringComparer.OrdinalIgnoreCase);

    public bool TryGetProfile(string profileKey, out CardUpgradeRateProfileData profile)
    {
        profile = null;
        if (string.IsNullOrWhiteSpace(profileKey) || profiles == null || profiles.Count == 0)
        {
            return false;
        }

        if (profiles.TryGetValue(profileKey, out CardUpgradeRateProfileData direct) && direct != null)
        {
            profile = direct;
            return true;
        }

        // YamlDotNet 역직렬화 시 기본 대소문자 구분 Dictionary로 교체되므로 선형 폴백 탐색을 수행합니다.
        foreach (KeyValuePair<string, CardUpgradeRateProfileData> kvp in profiles)
        {
            if (kvp.Value != null && string.Equals(kvp.Key, profileKey, StringComparison.OrdinalIgnoreCase))
            {
                profile = kvp.Value;
                return true;
            }
        }

        return false;
    }

    public static CardUpgradeRateTableData CreateDefault()
    {
        return new CardUpgradeRateTableData
        {
            profiles = new Dictionary<string, CardUpgradeRateProfileData>(StringComparer.OrdinalIgnoreCase)
            {
                [ForgeProfileKey] = new CardUpgradeRateProfileData
                {
                    choiceCount = 3,
                    commonWeight = 65f,
                    rareWeight = 25f,
                    uniqueWeight = 10f
                },
                [AltarProfileKey] = new CardUpgradeRateProfileData
                {
                    choiceCount = 3,
                    commonWeight = 20f,
                    rareWeight = 50f,
                    uniqueWeight = 30f
                }
            }
        };
    }
}
