using UnityEngine;
using System;
using System.Collections.Generic;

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
    public int UpgradeChoiceCountBonus { get; set; } = 0;
    public int BaseUpgradeRerollCount { get; set; } = DefaultBaseUpgradeRerollCount;
    public int BonusUpgradeRerollCount { get; set; } = 0;
    public int UpgradeRerollUsedCount { get; set; } = 0;
    private int _baseDrawCount = 5;
    private readonly Dictionary<string, int> _baseDrawCountModifiers = new Dictionary<string, int>(StringComparer.Ordinal);
    private int _baseDrawCountModifierSum = 0;

    /// <summary>
    /// 턴 시작 기본 드로우 장수 (기본값 + sourceId 기반 유물/효과 증감 합산, 최소 1 보장).
    /// setter는 기본값(_baseDrawCount)만 갱신해 유물 모디파이어와 독립적으로 유지됩니다.
    /// </summary>
    public int BaseDrawCount
    {
        get => Mathf.Max(1, _baseDrawCount + _baseDrawCountModifierSum);
        set => _baseDrawCount = value;
    }

    /// <summary>
    /// sourceId 단위로 기본 드로우 수 증감치를 등록하거나 갱신합니다. (비대칭 제거·하한 클램핑 드리프트 방지)
    /// </summary>
    public void SetBaseDrawCountModifier(string sourceId, int delta)
    {
        if (string.IsNullOrEmpty(sourceId)) return;
        _baseDrawCountModifiers[sourceId] = delta;
        RecalculateBaseDrawCountModifierSum();
    }

    /// <summary>
    /// 지정한 sourceId의 기본 드로우 수 모디파이어를 제거합니다. (이미 없으면 무동작)
    /// </summary>
    public bool RemoveBaseDrawCountModifier(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return false;
        if (_baseDrawCountModifiers.Remove(sourceId))
        {
            RecalculateBaseDrawCountModifierSum();
            return true;
        }
        return false;
    }

    public void ClearBaseDrawCountModifiers()
    {
        _baseDrawCountModifiers.Clear();
        _baseDrawCountModifierSum = 0;
    }

    private void RecalculateBaseDrawCountModifierSum()
    {
        int sum = 0;
        foreach (int delta in _baseDrawCountModifiers.Values)
        {
            sum += delta;
        }
        _baseDrawCountModifierSum = sum;
    }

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

    private int _manualBattleMapLockBypassCount = 0;
    private readonly HashSet<string> _battleMapLockBypassSources = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// 전투 중 탐험 지도를 통한 다음 노드 강제 이동을 허용하는 우회 카운트입니다.
    /// 0 이하를 대입하면 수동 카운트와 sourceId 집계 세트를 모두 초기화합니다.
    /// </summary>
    public int BattleMapLockBypassCount
    {
        get => Mathf.Max(0, _manualBattleMapLockBypassCount + _battleMapLockBypassSources.Count);
        set
        {
            if (value <= 0)
            {
                _manualBattleMapLockBypassCount = 0;
                _battleMapLockBypassSources.Clear();
            }
            else
            {
                _manualBattleMapLockBypassCount = value;
            }
        }
    }

    /// <summary>
    /// sourceId 단위로 전투 중 탐험 지도 이동 제한 우회 권한을 등록합니다.
    /// </summary>
    public void AddBattleMapLockBypassSource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return;
        _battleMapLockBypassSources.Add(sourceId);
    }

    /// <summary>
    /// 지정한 sourceId의 전투 중 탐험 지도 이동 제한 우회 권한을 제거합니다. (이미 없으면 무동작)
    /// </summary>
    public bool RemoveBattleMapLockBypassSource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return false;
        return _battleMapLockBypassSources.Remove(sourceId);
    }

    public void ClearBattleMapLockBypassSources()
    {
        _battleMapLockBypassSources.Clear();
    }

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
        UpgradeChoiceCountBonus = 0;
        BaseUpgradeRerollCount = DefaultBaseUpgradeRerollCount;
        BonusUpgradeRerollCount = 0;
        UpgradeRerollUsedCount = 0;
        _baseDrawCount = 5;
        ClearBaseDrawCountModifiers();
        BonusShopCardCount = 0;
        BonusShopRelicCount = 0;
        ShopRerollCount = 0;
        ShopCardRemovalCount = 0;
        _manualBattleMapLockBypassCount = 0;
        ClearBattleMapLockBypassSources();
    }
}