using System.Collections.Generic;
using GameItem.Types;

[System.Serializable]
public class DropTableData : IIdentifiable
{
    public string dropTableID { get; set; }                 // 드롭 테이블 고유 식별자

    // 등급별 등장 가중치 (공용 3단계: Common / Rare / Unique)
    public int commonWeight { get; set; } = 0;
    public int rareWeight { get; set; } = 0;
    public int uniqueWeight { get; set; } = 0;

    // 동적 필터 조건
    public List<ItemObtainSource> allowedObtainSources { get; set; } = new List<ItemObtainSource>(); // 허용 획득처 (비어있으면 Standard 전용)
    public List<string> allowedWeaponClasses { get; set; } = new List<string>(); // 허용할 무기군 키 (비어있으면 활성 플레이어 무기군 + 공용 적용)
    public List<string> allowedCardTypes { get; set; } = new List<string>();               // 허용할 카드 타입 (비어있으면 전체 대상)
    public List<string> excludedItemIDs { get; set; } = new List<string>();                // 드롭 풀에서 배제할 아이템 ID 목록

    // 고정/특정 아이템 풀 (지정 시 가중치/필터를 무시하고 이 리스트 내에서만 선택)
    public List<string> specificItemIDs { get; set; } = new List<string>();

    public string ID => dropTableID;
}
