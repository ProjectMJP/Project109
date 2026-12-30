using System.Collections.Generic;
using CardTypes;
using UnityEngine;

/// <summary>
/// 카드 호버 및 타깃팅 시 전투 타임라인 가상 미리보기 요청(<see cref="TimelinePreviewRequest"/>)을
/// 카드 수치 데이터와 공간 AoE 판정(L2 도메인)만으로 산출하는 도메인 빌더입니다.
/// </summary>
public sealed class TimelinePreviewBuilder
{
    public const float DefaultRegenDurationSeconds = 10f;

    private readonly HashSet<Vector2Int> _aoeCoordScratch = new HashSet<Vector2Int>();
    private readonly List<Vector2Int> _aoeListScratch = new List<Vector2Int>(32);

    /// <summary>
    /// 주어진 카드·시전자·명시적 타깃·전투원 목록으로부터 타임라인 미리보기 요청을 생성합니다.
    /// </summary>
    public TimelinePreviewRequest BuildPreviewRequest(
        Card card,
        Character playerChar,
        Character explicitTarget,
        IReadOnlyList<ICharacterController> combatants)
    {
        if (card == null || playerChar == null)
        {
            return TimelinePreviewRequest.None;
        }

        TimelinePreviewRequest request = new TimelinePreviewRequest
        {
            hasPreview = true,
            casterStaminaSpent = Mathf.Max(0, card.currentCost),
            targetCharacter = null,
            targetStaminaDelta = 0f,
            targetRegenFlatDelta = 0f,
            targetRegenPercentDelta = 0f,
            targetRegenDuration = 0f,
            targetGrantsStun = false,
            targetStunDuration = 0f,
        };

        CardData data = card.cardData;
        if (data == null)
        {
            return request;
        }

        Character resolvedTarget = ResolvePreviewTargetCharacter(card, playerChar, explicitTarget, combatants);
        float bonusRegen = card.GetEffectiveValue("bonusRegen");
        float bonusRegenPercent = card.GetEffectiveValue("bonusRegenPercent");
        float staminaLoss = card.GetEffectiveValue("staminaLoss");
        bool grantsStun = TryGetCardStunDuration(card, out float stunDuration);

        if ((bonusRegen > 0f || bonusRegenPercent > 0f) && data.parsedTargetType == TargetType.Self)
        {
            request.targetCharacter = playerChar;
            request.targetRegenFlatDelta = bonusRegen;
            request.targetRegenPercentDelta = bonusRegenPercent;

            float duration = card.GetEffectiveValue("duration");
            request.targetRegenDuration = duration > 0f ? duration : DefaultRegenDurationSeconds;
        }

        if (resolvedTarget != null && resolvedTarget != playerChar)
        {
            if (staminaLoss > 0f)
            {
                request.targetCharacter = resolvedTarget;
                request.targetStaminaDelta = -staminaLoss;
            }

            if (grantsStun)
            {
                request.targetCharacter = resolvedTarget;
                request.targetGrantsStun = true;
                request.targetStunDuration = stunDuration;
            }
        }
        else if (resolvedTarget == playerChar && grantsStun)
        {
            request.targetCharacter = playerChar;
            request.targetGrantsStun = true;
            request.targetStunDuration = stunDuration;
        }

        // 1회 분기 강화의 시전자 자가 스태미나·가속 효과(호흡 조절 / 가속 각인 / 과충전 등) 타임라인 미리보기 반영
        if (card.ExtraStaminaOnPlay > 0)
        {
            request.casterStaminaGain += card.ExtraStaminaOnPlay;
        }

        CardUpgradeExtraEffectData extraEffect = card.ExtraEffectOnPlay;
        if (extraEffect != null &&
            string.Equals(extraEffect.effectId, "SteelBreath", System.StringComparison.OrdinalIgnoreCase))
        {
            request.casterRegenPercentDelta += 0.25f;
            float dur = extraEffect.duration > 0f ? extraEffect.duration : 3.0f;
            request.casterRegenDuration = Mathf.Max(request.casterRegenDuration, dur);
        }

        IReadOnlyList<CardUpgradeStatModifierData> extraMods = card.ExtraStatModifiersOnPlay;
        if (extraMods != null)
        {
            for (int i = 0; i < extraMods.Count; i++)
            {
                CardUpgradeStatModifierData mod = extraMods[i];
                if (mod == null || string.IsNullOrEmpty(mod.statKey) || Mathf.Abs(mod.value) <= 0.0001f)
                {
                    continue;
                }

                if (!System.Enum.TryParse<StatModifierLifetime>(mod.lifetime, ignoreCase: true, out StatModifierLifetime parsedLifetime))
                {
                    parsedLifetime = StatModifierLifetime.DurationSeconds;
                }
                if (parsedLifetime == StatModifierLifetime.UntilTurnEnd)
                {
                    continue;
                }

                if (!System.Enum.TryParse<StatModifierOp>(mod.op, ignoreCase: true, out StatModifierOp parsedOp))
                {
                    parsedOp = StatModifierOp.Flat;
                }

                float modDuration = parsedLifetime == StatModifierLifetime.DurationSeconds ? Mathf.Max(0f, mod.duration) : 0f;
                if (StatTargetRegistry.AreEqual(mod.statKey, StatTargetRegistry.MaxStaminaKey))
                {
                    if (parsedOp == StatModifierOp.Percent)
                        request.casterMaxStaminaPercentDelta += mod.value;
                    else
                        request.casterMaxStaminaFlatDelta += mod.value;
                    request.casterMaxStaminaDuration = Mathf.Max(request.casterMaxStaminaDuration, modDuration);
                }
                else if (StatTargetRegistry.AreEqual(mod.statKey, StatTargetRegistry.StaminaRegenKey))
                {
                    if (parsedOp == StatModifierOp.Percent)
                        request.casterRegenPercentDelta += mod.value;
                    else
                        request.casterRegenFlatDelta += mod.value;
                    request.casterRegenDuration = Mathf.Max(request.casterRegenDuration, modDuration);
                }
            }
        }

        return request;
    }

    /// <summary>
    /// 명시적 타깃이 없을 때 카드의 타깃 유형(Self/AllEnemies/AreaSelf/Directional)과
    /// 현재 맵 AoE/사거리 기준으로 대표 미리보기 대상 캐릭터를 산출합니다.
    /// </summary>
    public Character ResolvePreviewTargetCharacter(
        Card card,
        Character playerChar,
        Character explicitTarget,
        IReadOnlyList<ICharacterController> combatants)
    {
        if (explicitTarget != null && !explicitTarget.isDead)
        {
            return explicitTarget;
        }

        if (card == null || card.cardData == null || playerChar == null || combatants == null)
        {
            return null;
        }

        TargetType targetType = card.cardData.parsedTargetType;
        if (targetType == TargetType.Self)
        {
            return playerChar;
        }

        if (targetType == TargetType.AllEnemies)
        {
            for (int i = 0; i < combatants.Count; i++)
            {
                Character c = combatants[i]?.controlledCharacter;
                if (c != null && !c.isDead && playerChar.IsHostileTo(c))
                {
                    return c;
                }
            }
            return null;
        }

        if (targetType == TargetType.AreaSelf || targetType == TargetType.Directional)
        {
            Tile playerTile = playerChar.characterMove != null ? playerChar.characterMove.GetCurrentTile() : null;
            if (playerTile == null) return null;

            IReadOnlyList<EffectArea> effectiveAreas = card.GetEffectiveEffectAreaList();
            if (GameMap.current != null && effectiveAreas != null && effectiveAreas.Count > 0)
            {
                LookDirection facing = playerChar.characterMove != null ? playerChar.characterMove.facingDirection : LookDirection.East;
                Vector2Int originCoord = playerTile.GetCoord();
                CharacterFaction? casterFaction = playerChar != null ? (CharacterFaction?)playerChar.faction : null;
                GameMap.current.CalculateCardAoECoordsNonAlloc(originCoord, originCoord, card, facing, _aoeListScratch, casterFaction);

                _aoeCoordScratch.Clear();
                for (int i = 0; i < _aoeListScratch.Count; i++)
                {
                    _aoeCoordScratch.Add(_aoeListScratch[i]);
                }
                _aoeListScratch.Clear();
                if (targetType == TargetType.AreaSelf)
                {
                    _aoeCoordScratch.Add(originCoord);
                }

                for (int i = 0; i < combatants.Count; i++)
                {
                    Character c = combatants[i]?.controlledCharacter;
                    if (c == null || c.isDead || !playerChar.IsHostileTo(c)) continue;
                    Tile enemyTile = c.characterMove != null ? c.characterMove.GetCurrentTile() : null;
                    if (enemyTile != null && _aoeCoordScratch.Contains(enemyTile.GetCoord()))
                    {
                        return c;
                    }
                }
                return null;
            }

            if (targetType == TargetType.AreaSelf)
            {
                int minDist = card.GetEffectiveMinDistance();
                int maxDist = card.GetEffectiveMaxDistance();
                for (int i = 0; i < combatants.Count; i++)
                {
                    Character c = combatants[i]?.controlledCharacter;
                    if (c == null || c.isDead || !playerChar.IsHostileTo(c)) continue;
                    Tile enemyTile = c.characterMove != null ? c.characterMove.GetCurrentTile() : null;
                    if (enemyTile != null)
                    {
                        int dist = Tile.GetDistance(playerTile, enemyTile);
                        if (dist >= minDist && dist <= maxDist)
                        {
                            return c;
                        }
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 카드의 구조화된 수치 키에서 기절 부여 여부와 지속 시간을 판정합니다.
    /// (로컬라이제이션 문자열 파싱을 수행하지 않습니다.)
    /// </summary>
    private static bool TryGetCardStunDuration(Card card, out float stunDuration)
    {
        float durationVal = card.GetEffectiveValue("stunDuration");
        if (durationVal > 0f)
        {
            stunDuration = durationVal;
            return true;
        }

        float stunVal = card.GetEffectiveValue("stun");
        if (stunVal > 0f)
        {
            stunDuration = stunVal;
            return true;
        }

        float stunStack = card.GetEffectiveValue("stunStack");
        if (stunStack > 0f)
        {
            stunDuration = stunStack;
            return true;
        }

        float stunTurns = card.GetEffectiveValue("stunTurns");
        if (stunTurns > 0f)
        {
            stunDuration = stunTurns;
            return true;
        }

        stunDuration = 0f;
        return false;
    }
}
