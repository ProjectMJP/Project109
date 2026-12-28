using UnityEngine;

public enum EncountType
{
    None,       //비어있음
    Elite,      //엘리트 몬스터
    Boss,       //보스
    Store,      //상점
    Restore,    //휴식
    Battle,     //전투
    SecretBox,  //박스
    Secret,     //비밀
    Forge,      //대장간/제단 (카드 강화 전담)
}

/// <summary>
/// 진엔딩 3대 진실의 열쇠 노드 구분입니다.
/// </summary>
public enum TruthKeyType
{
    None = 0,
    Emerald = 1, // 강화 엘리트 (8~12층, 안개 관통 전역 마커)
    Ruby = 2,    // 망각의 샘 영혼 정화
    Sapphire = 3 // 보물 상자 유물 포기 (안개 관통 전역 마커)
}

/// <summary>
/// EncountType 열거형 관련 판정 확장 메서드 모음입니다.
/// </summary>
public static class EncountTypeExtensions
{
    /// <summary>
    /// 일반 전투, 엘리트, 보스 등 전투가 발생하는 조우 타입인지 여부를 반환합니다.
    /// </summary>
    public static bool IsCombat(this EncountType encountType)
    {
        return encountType == EncountType.Battle
            || encountType == EncountType.Elite
            || encountType == EncountType.Boss;
    }
}

public enum ExtraEncountType
{
    None,
    Insight,    //천리안
    ShineWell   //빛나는 우물
}

public enum BattleExtraRewardType
{
    None,
    Card,       //희귀등급 이상의 카드
    Relic,      //일반 등급 이상의 유물
    Gold        //보너스 재화
}

[System.Serializable]
public class EncounterData
{
    public string locationType;
    public EncountType encountType;
    public ExtraEncountType extraEncountType;
    public BattleExtraRewardType battleExtraRewardType;

    // 맵 데이터, 이벤트 데이터, 배틀 데이터 및 스폰 배치 시드는 직렬화 및 결정론적 생성을 위해 ID/정수 형태로 보유
    public string mapDataId;
    public string interactableDataId;
    public string battleDataId;
    public int stageSeed;

    public EncounterData()
    {
        locationType = LocationTypeRegistry.DefaultLocationKey;
        encountType = EncountType.None;
        extraEncountType = ExtraEncountType.None;
        battleExtraRewardType = BattleExtraRewardType.None;
        mapDataId = string.Empty;
        interactableDataId = string.Empty;
        battleDataId = string.Empty;
        stageSeed = 0;
    }
}
