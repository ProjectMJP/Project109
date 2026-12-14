using UnityEngine;
using System;

[System.Serializable]
public class PlayerStat
{
    [System.NonSerialized] public Player player;

    public event Action<int> OnGoldChanged;

    private int _inGameCurrencyGold;
    public int InGameCurrencyGold 
    { 
        get => _inGameCurrencyGold; 
        set 
        { 
            int diff = value - _inGameCurrencyGold;
            _inGameCurrencyGold = value; 
            OnGoldChanged?.Invoke(_inGameCurrencyGold); 
            if (player != null && player.eventBus != null)
            {
                if (diff > 0)
                    PlayerEventDispatcher.DispatchAddGold(player.eventBus, diff);
                else if (diff < 0)
                    PlayerEventDispatcher.DispatchRemoveGold(player.eventBus, -diff);
            }
        } 
    }
    public event Action<int> OnMemorySharpChanged;

    private int _inGameCurrencyMemorySharp;
    public int InGameCurrencyMemorySharp 
    { 
        get => _inGameCurrencyMemorySharp; 
        set 
        { 
            int diff = value - _inGameCurrencyMemorySharp;
            _inGameCurrencyMemorySharp = value; 
            OnMemorySharpChanged?.Invoke(_inGameCurrencyMemorySharp); 
            if (player != null && player.eventBus != null)
            {
                if (diff > 0)
                    PlayerEventDispatcher.DispatchAddMemorySharp(player.eventBus, diff);
                else if (diff < 0)
                    PlayerEventDispatcher.DispatchRemoveMemorySharp(player.eventBus, -diff);
            }
        } 
    }
    public const int DefaultBaseUpgradeRerollCount = 2;

    public int MapFloorCheckStartLength { get; set; }
    public int MapFloorCheckLength { get; set; } = 3;
    public int MapRevealRandomCount { get; set; }
    public int RewardCardCount { get; set; } = 4;
    public int RewardRelicCount { get; set; } = 3;
    public int UpgradeChoiceCount { get; set; } = 3;
    public int BaseUpgradeRerollCount { get; set; } = DefaultBaseUpgradeRerollCount;
    public int BonusUpgradeRerollCount { get; set; } = 0;
    public int UpgradeRerollUsedCount { get; set; } = 0;
    public int BaseDrawCount { get; set; } = 5;
    public int BonusShopCardCount { get; set; } = 0;
    public int BonusShopRelicCount { get; set; } = 0;
    public int ShopRerollCount { get; set; } = 0;
    public int ShopCardRemovalCount { get; set; } = 0;

    /// <summary>이번 런에서 사용 가능한 최대 카드 강화 리롤 횟수 (기본 2회 + 유물·보너스).</summary>
    public int MaxUpgradeRerollCount => Mathf.Max(0, BaseUpgradeRerollCount + BonusUpgradeRerollCount);

    /// <summary>이번 런에서 남은 카드 강화 리롤 횟수 (런 도중 리필 없음).</summary>
    public int RemainingUpgradeRerolls => Mathf.Max(0, MaxUpgradeRerollCount - Mathf.Max(0, UpgradeRerollUsedCount));

    /// <summary>
    /// 남은 강화 리롤 횟수가 1회 이상일 때 1회를 차감하고 true를 반환합니다.
    /// </summary>
    public bool TryConsumeUpgradeReroll()
    {
        if (RemainingUpgradeRerolls <= 0)
        {
            return false;
        }

        UpgradeRerollUsedCount = Mathf.Max(0, UpgradeRerollUsedCount) + 1;
        return true;
    }

    /// <summary>
    /// 전투 중 탐험 지도를 통한 다음 노드 강제 이동을 허용하는 우회 카운트입니다.
    /// </summary>
    public int BattleMapLockBypassCount { get; set; } = 0;

    /// <summary>
    /// 전투 중 탐험 지도 이동 제한을 우회할 수 있는지 여부입니다.
    /// </summary>
    public bool CanBypassBattleMapLock => BattleMapLockBypassCount > 0;

    /// <summary>
    /// 유물 장착 복원 또는 신규 런 초기화 전에 파생 세션 스탯 수치를 표준 기본값으로 리셋합니다.
    /// </summary>
    public void ResetSessionDefaults()
    {
        MapFloorCheckStartLength = 0;
        MapFloorCheckLength = 3;
        MapRevealRandomCount = 0;
        RewardCardCount = 4;
        RewardRelicCount = 3;
        UpgradeChoiceCount = 3;
        BaseUpgradeRerollCount = DefaultBaseUpgradeRerollCount;
        BonusUpgradeRerollCount = 0;
        UpgradeRerollUsedCount = 0;
        BaseDrawCount = 5;
        BonusShopCardCount = 0;
        BonusShopRelicCount = 0;
        ShopRerollCount = 0;
        ShopCardRemovalCount = 0;
        BattleMapLockBypassCount = 0;
    }
}