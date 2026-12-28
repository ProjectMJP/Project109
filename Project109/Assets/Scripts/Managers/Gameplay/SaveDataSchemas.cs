using System;
using System.Collections.Generic;

/// <summary>
/// 세이브 파일 로드 결과 상태입니다.
/// </summary>
public enum SaveLoadStatus
{
    Success,
    RecoveredFromBackup,
    NotFound,
    Corrupted,
    NewerVersion
}

[Serializable]
public class CardSaveEntry
{
    // 미기재(구버전 v0) 세이브와 실제 0번 카드 runtimeID를 구분하기 위해 기본값 -1을 유지합니다.
    public int runtimeId = -1;
    public string cardId;
    public string appliedUpgradeId;
    public float appliedUpgradeRatio;
}

[Serializable]
public class RelicSaveEntry
{
    public string relicName;
    public int counter;
}

[Serializable]
public class ActiveShopItemSaveEntry
{
    public string itemId;
    public int basePrice;
    public bool isSold;
    public bool isOnSale;
    public float discountRate;
}

[Serializable]
public class ActiveShopSaveData
{
    public bool isValid;
    public int nodeFloor = -1;
    public int nodeIndex = -1;
    public int visitRerollCount;
    public bool hasUsedCardRemoval;
    public List<ActiveShopItemSaveEntry> cards = new List<ActiveShopItemSaveEntry>();
    public List<ActiveShopItemSaveEntry> relics = new List<ActiveShopItemSaveEntry>();

    public ActiveShopSaveData Clone()
    {
        ActiveShopSaveData copy = new ActiveShopSaveData
        {
            isValid = isValid,
            nodeFloor = nodeFloor,
            nodeIndex = nodeIndex,
            visitRerollCount = visitRerollCount,
            hasUsedCardRemoval = hasUsedCardRemoval
        };

        if (cards != null)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                ActiveShopItemSaveEntry c = cards[i];
                if (c == null) continue;
                copy.cards.Add(new ActiveShopItemSaveEntry
                {
                    itemId = c.itemId,
                    basePrice = c.basePrice,
                    isSold = c.isSold,
                    isOnSale = c.isOnSale,
                    discountRate = c.discountRate
                });
            }
        }

        if (relics != null)
        {
            for (int i = 0; i < relics.Count; i++)
            {
                ActiveShopItemSaveEntry r = relics[i];
                if (r == null) continue;
                copy.relics.Add(new ActiveShopItemSaveEntry
                {
                    itemId = r.itemId,
                    basePrice = r.basePrice,
                    isSold = r.isSold,
                    isOnSale = r.isOnSale,
                    discountRate = r.discountRate
                });
            }
        }

        return copy;
    }
}

[Serializable]
public class RunSaveData
{
    public const int CurrentVersion = 2;

    // JsonUtility.FromJson이 필드 미기재 v0 세이브를 0으로 읽도록 기본값을 0으로 유지합니다.
    public int version;

    public string currentMapName;
    public int currentStageLevel;
    public int currentExploreMapFloor;

    // 현재 및 이전 노드 위치 좌표 (인덱스)
    public int currentExploreNodeFloor = -1;
    public int currentExploreNodeIndex = -1;
    public int beforeExploreNodeFloor = -1;
    public int beforeExploreNodeIndex = -1;

    public ExploreMapData exploreMapData; // 신규 맵 데이터 구조 저장용
    public int runSeed; // 런 전체 결정론 재현용 시드 (0이면 구버전 세이브)
    public int rewardRollCount; // 런 내 누적 보상 추첨 시퀀스 카운터 (세이브·로드 시 RNG 스텝 연속성 유지)

    public int playerGold;
    public int playerMemorySharp;
    public int playerShopRerollCount;
    public int playerShopCardRemovalCount;
    public int playerUpgradeRerollUsedCount;

    public float playerCurHealth;
    public CharacterStat playerCharacterStat; // 플레이어 전체 스탯 데이터 (영구 업그레이드 포함)

    public bool isInDungeon; // 현재 던전 진행 중인지 여부 (은신처/던전 판정용)

    public List<CardSaveEntry> playerDeckCards = new List<CardSaveEntry>();
    public List<RelicSaveEntry> playerRelicStates = new List<RelicSaveEntry>();
    public List<PendingRewardEntry> pendingRewards = new List<PendingRewardEntry>();
    public ActiveShopSaveData activeShopState;

    // 시작 무장(진열대) 선택, 현재 무기군(string 키 고정), 해금 상태 및 무기군별 일반 클리어 기록 저장용
    public string selectedStarterKitId;
    public string currentWeaponClass;
    public List<string> unlockedStarterKitIds = new List<string>();
    public List<string> unlockedLoreKeys = new List<string>();
    public List<string> clearedWeaponClasses = new List<string>();

    // 영구 서사 진행도 저장용 (저장형 플래그 + 열람한 대화 ID 이력; 모드 삭제 시 고아 경고 팝업 제외·무해 보존)
    public List<FlagSaveEntry> narrativeFlags = new List<FlagSaveEntry>();
    public List<string> seenDialogueIds = new List<string>();

    // 저장 시점에 활성화된 모드 ID 목록 ("Core" + 유저 모드 폴더명 오름차순)
    public List<string> activeModIds = new List<string>();
}

/// <summary>
/// 세이브 로드 시 삭제·비활성화된 모드의 고아 ID(미발견 카드·유물·키트·맵·전투·이벤트 등) 검증 결과입니다.
/// </summary>
public sealed class SaveOrphanValidationResult
{
    public List<string> MissingModIds { get; } = new List<string>();
    public string MissingStarterKitId { get; set; }
    public string MissingWeaponClass { get; set; }
    public List<string> MissingCardIds { get; } = new List<string>();
    public List<string> MissingUpgradeIds { get; } = new List<string>();
    public List<string> MissingRelicIds { get; } = new List<string>();
    public List<string> MissingBattleIds { get; } = new List<string>();
    public List<string> MissingInteractableIds { get; } = new List<string>();
    public List<string> MissingDropTableIds { get; } = new List<string>();
    public List<string> MissingMapIds { get; } = new List<string>();
    public List<string> MissingLocationIds { get; } = new List<string>();

    public bool HasOrphanContentIds =>
        !string.IsNullOrEmpty(MissingStarterKitId) ||
        !string.IsNullOrEmpty(MissingWeaponClass) ||
        MissingCardIds.Count > 0 ||
        MissingUpgradeIds.Count > 0 ||
        MissingRelicIds.Count > 0 ||
        MissingBattleIds.Count > 0 ||
        MissingInteractableIds.Count > 0 ||
        MissingDropTableIds.Count > 0 ||
        MissingMapIds.Count > 0 ||
        MissingLocationIds.Count > 0;

    public bool HasOrphans => HasOrphanContentIds;

    public string BuildWarningMessage()
    {
        var lines = new List<string>
        {
            "현재 로드된 모드에서 찾을 수 없는 세이브 항목(고아 ID)이 감지되었습니다."
        };

        if (MissingModIds.Count > 0)
            lines.Add($"• 누락된 모드: {string.Join(", ", MissingModIds)}");
        if (!string.IsNullOrEmpty(MissingStarterKitId))
            lines.Add($"• 장착 무기 키트: {MissingStarterKitId}");
        if (!string.IsNullOrEmpty(MissingWeaponClass))
            lines.Add($"• 장착 무기군: {MissingWeaponClass}");
        if (MissingCardIds.Count > 0)
            lines.Add($"• 카드({MissingCardIds.Count}건): {FormatPreview(MissingCardIds)}");
        if (MissingUpgradeIds.Count > 0)
            lines.Add($"• 카드 강화({MissingUpgradeIds.Count}건): {FormatPreview(MissingUpgradeIds)}");
        if (MissingRelicIds.Count > 0)
            lines.Add($"• 유물({MissingRelicIds.Count}건): {FormatPreview(MissingRelicIds)}");
        if (MissingBattleIds.Count > 0)
            lines.Add($"• 전투 데이터({MissingBattleIds.Count}건): {FormatPreview(MissingBattleIds)}");
        if (MissingInteractableIds.Count > 0)
            lines.Add($"• 이벤트/상호작용({MissingInteractableIds.Count}건): {FormatPreview(MissingInteractableIds)}");
        if (MissingDropTableIds.Count > 0)
            lines.Add($"• 드롭 테이블({MissingDropTableIds.Count}건): {FormatPreview(MissingDropTableIds)}");
        if (MissingMapIds.Count > 0)
            lines.Add($"• 맵 데이터({MissingMapIds.Count}건): {FormatPreview(MissingMapIds)}");
        if (MissingLocationIds.Count > 0)
            lines.Add($"• 지역 데이터({MissingLocationIds.Count}건): {FormatPreview(MissingLocationIds)}");

        lines.Add(string.Empty);
        lines.Add("• [타이틀로 돌아가기]: 세이브를 보존한 채 타이틀로 복귀합니다.");
        lines.Add("• [런 포기 후 은신처 귀환]: 영구 메타(기억의 조각·해금)를 보존하고 은신처로 복귀합니다.");
        return string.Join("\n", lines);
    }

    private static string FormatPreview(List<string> ids)
    {
        if (ids == null || ids.Count == 0) return string.Empty;
        if (ids.Count <= 3) return string.Join(", ", ids);
        return $"{ids[0]}, {ids[1]}, {ids[2]} 외 {ids.Count - 3}건";
    }
}
