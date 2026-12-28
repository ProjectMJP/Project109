using System;
using EventStructs;
using UnityEngine;

/// <summary>
/// 타일 위에 설치되어 지정된 시간(초) 또는 전투 종료까지 유지되는 데이터 구동형 전술 장판(Zone)입니다.
/// 산성 감속 장판(망각의 점액) 및 지속 화염/망각 장판(황금빛 켄타우로스 장군)에 공용으로 사용됩니다.
/// </summary>
public class TimedTileZone : ITileHazard
{
    public string HazardId { get; private set; }
    public Tile OccupiedTile { get; private set; }
    public bool IsActive { get; private set; } = true;
    public Character Owner { get; private set; }
    public HazardTargetFaction TargetFaction { get; private set; }

    public float DamageAmount { get; private set; }
    public float RemainingDuration { get; private set; }
    public bool IsPermanent => RemainingDuration < 0f;
    public int MoveRangePenalty { get; private set; }
    public string StatusEffectId { get; private set; }
    public int StatusEffectStacks { get; private set; }
    public float StatusEffectDuration { get; private set; }
    private readonly string _slowModifierId;

    public TimedTileZone(
        string hazardId,
        Character owner,
        HazardTargetFaction targetFaction,
        float damageAmount,
        float durationSeconds,
        int moveRangePenalty = 0,
        string statusEffectId = null,
        int statusEffectStacks = 0,
        float statusEffectDuration = 0f)
    {
        HazardId = string.IsNullOrEmpty(hazardId) ? "TimedZone" : hazardId;
        Owner = owner;
        TargetFaction = targetFaction;
        DamageAmount = Mathf.Max(0f, damageAmount);
        RemainingDuration = durationSeconds;
        MoveRangePenalty = Mathf.Max(0, moveRangePenalty);
        StatusEffectId = statusEffectId ?? string.Empty;
        StatusEffectStacks = Mathf.Max(0, statusEffectStacks);
        StatusEffectDuration = statusEffectDuration;
        _slowModifierId = "ZoneSlow_" + HazardId;
        IsActive = true;
    }

    public bool CanAffect(Character unit)
    {
        if (!IsActive || unit == null || unit.isDead) return false;
        if (TargetFaction == HazardTargetFaction.All || Owner == null) return true;
        return Owner.IsHostileTo(unit);
    }

    public void InitializeOnTile(Tile tile)
    {
        if (OccupiedTile != null && OccupiedTile != tile)
        {
            OccupiedTile.RemoveZone(this);
        }

        OccupiedTile = tile;
        IsActive = true;
        if (OccupiedTile != null)
        {
            OccupiedTile.AddOrRefreshZone(this);
        }
    }

    public void OnUnitEnter(Character unit)
    {
        if (!CanAffect(unit)) return;

        if (DamageAmount > 0f)
        {
            DamageInfo dmgInfo = new DamageInfo(Owner, unit, DamageAmount, DamageFlag.NoCasterEvents);
            dmgInfo.SetIgnoreFacing();
            unit.TakeDamage(dmgInfo);
        }

        if (unit.isDead) return;

        if (MoveRangePenalty > 0)
        {
            unit.AddOrRefreshStatModifier(
                _slowModifierId,
                StatTargetRegistry.MoveRangeId,
                StatModifierOp.Flat,
                -MoveRangePenalty,
                StatModifierLifetime.UntilTurnEnd,
                0,
                isBattleScoped: true);
            unit.curMoveRange = Mathf.Max(0, unit.curMoveRange - MoveRangePenalty);
        }

        if (!string.IsNullOrEmpty(StatusEffectId) && StatusEffectStacks > 0)
        {
            float dur = StatusEffectDuration > 0f ? StatusEffectDuration : 999f;
            unit.TakeEffect(Owner, StatusEffectId, StatusEffectStacks, dur);
        }
    }

    public void OnUnitExit(Character unit)
    {
    }

    public bool TryRefresh(ITileHazard incoming)
    {
        if (incoming is TimedTileZone other && !ReferenceEquals(other, this))
        {
            DamageAmount = Mathf.Max(DamageAmount, other.DamageAmount);
            MoveRangePenalty = Mathf.Max(MoveRangePenalty, other.MoveRangePenalty);
            if (other.IsPermanent || IsPermanent)
            {
                RemainingDuration = -1f;
            }
            else
            {
                RemainingDuration = Mathf.Max(RemainingDuration, other.RemainingDuration);
            }
            Owner = other.Owner;
            TargetFaction = other.TargetFaction;
            if (!string.IsNullOrEmpty(other.StatusEffectId) && other.StatusEffectStacks > 0)
            {
                StatusEffectId = other.StatusEffectId;
                StatusEffectStacks = other.StatusEffectStacks;
                StatusEffectDuration = other.StatusEffectDuration;
            }
            Rearm();
            return true;
        }
        return false;
    }

    /// <summary>
    /// 전투 실시간 틱을 진행합니다. 만료되어 제거되어야 하면 true를 반환합니다.
    /// </summary>
    public bool Tick(float dt)
    {
        if (!IsActive) return true;
        if (IsPermanent || dt <= 0f) return false;

        RemainingDuration -= dt;
        if (RemainingDuration <= 0f)
        {
            Disarm();
            if (OccupiedTile != null)
            {
                OccupiedTile.RemoveZone(this);
                OccupiedTile = null;
            }
            return true;
        }
        return false;
    }

    public void Disarm()
    {
        IsActive = false;
    }

    public void Rearm()
    {
        IsActive = true;
    }
}
