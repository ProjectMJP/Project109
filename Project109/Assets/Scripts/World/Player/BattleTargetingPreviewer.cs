using System;
using System.Collections.Generic;
using CardTypes;
using EventStructs;
using UnityEngine;

/// <summary>
/// 전투 중 카드 타깃팅 피격 예정 대상 수집, 타임라인/사이드 HUD/월드 하이라이트 동기화,
/// 및 방향·버프 보정이 반영된 예상 피해 미리보기를 전담하는 클래스.
/// </summary>
public class BattleTargetingPreviewer
{
    private readonly Character _controlledCharacter;
    private readonly BattleTargetQuery _targetQuery;
    private readonly IReadOnlyList<Character> _multiSelectedTargets;

    private Vector2Int _lastHoveredCoord = new Vector2Int(-999, -999);
    private Character _lastHoveredTargetingChar;
    private readonly List<Character> _targetingPreviewBuffer = new List<Character>(8);
    private readonly HashSet<Vector2Int> _targetingAoeCoordBuffer = new HashSet<Vector2Int>();
    private readonly List<Character> _appliedWorldTargetingHighlights = new List<Character>(8);
    private readonly List<Character> _appliedDamagePreviewTargets = new List<Character>(8);
    private readonly List<Character> _immediateHoverPreviewBuffer = new List<Character>(8);
    private readonly List<Vector2Int> _aoeListScratch = new List<Vector2Int>(32);

    private static readonly List<Func<IReadOnlyList<Character>, Card, bool>> _timelinePreviewHandlers
        = new List<Func<IReadOnlyList<Character>, Card, bool>>(4);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _timelinePreviewHandlers.Clear();
        OnExternalTargetingTargetsChanged = null;
        OnTargetingPreviewCleared = null;
    }

    /// <summary>
    /// 타임라인 패널 등 L4 UI가 타깃팅 하이라이트를 위임 처리할 때 구독하는 브릿지 이벤트입니다.
    /// 핸들러가 true를 반환하면 월드 폴백 하이라이트 갱신을 생략합니다. (GetInvocationList 할당 제거)
    /// </summary>
    public static event Func<IReadOnlyList<Character>, Card, bool> OnTimelineTargetingPreviewRequested
    {
        add
        {
            if (value != null && !_timelinePreviewHandlers.Contains(value))
            {
                _timelinePreviewHandlers.Add(value);
            }
        }
        remove
        {
            if (value != null)
            {
                _timelinePreviewHandlers.Remove(value);
            }
        }
    }

    /// <summary>
    /// 타임라인 위임이 없을 때 사이드 HUD 등 외부 UI에 타깃팅 대상 목록을 전달하는 이벤트입니다.
    /// </summary>
    public static event Action<IReadOnlyList<Character>> OnExternalTargetingTargetsChanged;

    /// <summary>
    /// 모든 타깃팅 하이라이트 프리뷰가 초기화될 때 발행되는 이벤트입니다.
    /// </summary>
    public static event Action OnTargetingPreviewCleared;

    public IReadOnlyList<Character> TargetingPreviewBuffer => _targetingPreviewBuffer;

    public BattleTargetingPreviewer(
        Character controlledCharacter,
        BattleTargetQuery targetQuery,
        IReadOnlyList<Character> multiSelectedTargets)
    {
        _controlledCharacter = controlledCharacter;
        _targetQuery = targetQuery;
        _multiSelectedTargets = multiSelectedTargets;
    }

    /// <summary>
    /// 호버된 타일 좌표와 직접 호버 캐릭터가 이전 프레임과 동일한지 확인하고, 변경된 경우 캐시를 갱신합니다.
    /// </summary>
    public bool TryUpdateHoverCache(Vector2Int hoveredCoord, Character directHoveredChar)
    {
        if (hoveredCoord == _lastHoveredCoord && ReferenceEquals(directHoveredChar, _lastHoveredTargetingChar))
        {
            return false;
        }

        _lastHoveredCoord = hoveredCoord;
        _lastHoveredTargetingChar = directHoveredChar;
        return true;
    }

    /// <summary>
    /// 호버 좌표 및 직접 호버 캐릭터 캐시를 초기화합니다.
    /// </summary>
    public void ResetHoverCache()
    {
        _lastHoveredCoord = new Vector2Int(-999, -999);
        _lastHoveredTargetingChar = null;
    }

    /// <summary>
    /// 현재 호버 상태 기준으로 피격 예정 대상을 내부 재사용 버퍼에 수집한 뒤, 하이라이트와 예상 피해 미리보기를 일괄 갱신합니다.
    /// </summary>
    public void UpdateHoverPreview(
        Card card,
        Tile hoveredTile,
        Vector2Int hoveredCoord,
        bool isInRange,
        Character directHoveredChar)
    {
        CollectTargetingPreviewTargets(
            card,
            hoveredTile,
            hoveredCoord,
            isInRange,
            directHoveredChar,
            _targetingPreviewBuffer);
        ApplyTargetingHighlights(_targetingPreviewBuffer, card);
        UpdateDamagePreviews(card, _targetingPreviewBuffer, hoveredCoord);
    }

    /// <summary>
    /// 현재 호버 상태와 다중 선택 확정 목록(_multiSelectedTargets)을 종합해 피격·적용 예정 캐릭터 목록을 GC 없이 수집합니다.
    /// </summary>
    public void CollectTargetingPreviewTargets(
        Card card,
        Tile hoveredTile,
        Vector2Int hoveredCoord,
        bool isInRange,
        Character directHoveredChar,
        List<Character> results)
    {
        if (results == null) return;
        results.Clear();

        if (_multiSelectedTargets != null)
        {
            for (int i = 0; i < _multiSelectedTargets.Count; i++)
            {
                Character selected = _multiSelectedTargets[i];
                if (selected != null && !selected.isDead && !BattleTargetQuery.ContainsCharacter(results, selected))
                {
                    results.Add(selected);
                }
            }
        }

        if (!isInRange || hoveredTile == null || card == null || card.cardData == null)
        {
            return;
        }

        TargetType targetType = card.cardData.parsedTargetType;
        switch (targetType)
        {
            case TargetType.AllEnemies:
                _targetQuery.CollectAllMatchingCombatants(isFriendlyTarget: false, results);
                break;

            case TargetType.AllAllies:
                _targetQuery.CollectAllMatchingCombatants(isFriendlyTarget: true, results);
                break;

            case TargetType.Self:
                if (_controlledCharacter != null && !_controlledCharacter.isDead && !BattleTargetQuery.ContainsCharacter(results, _controlledCharacter))
                {
                    results.Add(_controlledCharacter);
                }
                break;

            case TargetType.MultiEnemy:
                {
                    Character candidate = directHoveredChar != null ? directHoveredChar : hoveredTile.occupyingCharacter;
                    if (_targetQuery.IsCharacterMatchingTargetType(candidate, isFriendlyTarget: false) && !BattleTargetQuery.ContainsCharacter(results, candidate))
                    {
                        results.Add(candidate);
                    }
                    break;
                }

            case TargetType.SingleAlly:
                {
                    Character candidate = directHoveredChar != null ? directHoveredChar : hoveredTile.occupyingCharacter;
                    if (_targetQuery.IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true) && !BattleTargetQuery.ContainsCharacter(results, candidate))
                    {
                        results.Add(candidate);
                    }
                    break;
                }

            default:
                {
                    _targetingAoeCoordBuffer.Clear();
                    Tile playerTile = (_controlledCharacter != null && _controlledCharacter.characterMove != null)
                        ? _controlledCharacter.characterMove.GetCurrentTile()
                        : null;
                    Vector2Int playerCoord = playerTile != null ? playerTile.GetCoord() : Vector2Int.zero;
                    LookDirection facing = (_controlledCharacter != null && _controlledCharacter.characterMove != null)
                        ? _controlledCharacter.characterMove.facingDirection
                        : LookDirection.East;

                    if (GameMap.current != null)
                    {
                        CharacterFaction? casterFaction = _controlledCharacter != null ? (CharacterFaction?)_controlledCharacter.faction : null;
                        GameMap.current.CalculateCardAoECoordsNonAlloc(playerCoord, hoveredCoord, card, facing, _aoeListScratch, casterFaction);
                        if (_aoeListScratch.Count > 0)
                        {
                            for (int i = 0; i < _aoeListScratch.Count; i++)
                            {
                                _targetingAoeCoordBuffer.Add(_aoeListScratch[i]);
                            }
                            _aoeListScratch.Clear();
                        }
                        else
                        {
                            _targetingAoeCoordBuffer.Add(hoveredCoord);
                        }
                    }
                    else
                    {
                        _targetingAoeCoordBuffer.Add(hoveredCoord);
                    }

                    _targetQuery.CollectCharactersInCoordsNonAlloc(_targetingAoeCoordBuffer, targetType, results);

                    if (hoveredTile.occupyingCharacter != null && _targetingAoeCoordBuffer.Contains(hoveredCoord))
                    {
                        Character tileChar = hoveredTile.occupyingCharacter;
                        if (_targetQuery.IsCharacterMatchingTargetType(tileChar, isFriendlyTarget: false) && !BattleTargetQuery.ContainsCharacter(results, tileChar))
                        {
                            results.Add(tileChar);
                        }
                    }

                    if (targetType == TargetType.SingleEnemy &&
                        _targetQuery.IsCharacterMatchingTargetType(directHoveredChar, isFriendlyTarget: false) &&
                        !BattleTargetQuery.ContainsCharacter(results, directHoveredChar))
                    {
                        Tile directTile = directHoveredChar.characterMove != null ? directHoveredChar.characterMove.GetCurrentTile() : null;
                        bool matchesAoe = directTile == null
                            ? _targetingAoeCoordBuffer.Contains(hoveredCoord)
                            : _targetingAoeCoordBuffer.Contains(directTile.GetCoord());

                        if (matchesAoe)
                        {
                            bool withinRange = true;
                            if (playerTile != null && directTile != null)
                            {
                                int dist = Tile.GetDistance(playerTile, directTile);
                                withinRange = dist >= card.GetEffectiveMinDistance() && dist <= card.GetEffectiveMaxDistance();
                            }
                            if (withinRange)
                            {
                                results.Add(directHoveredChar);
                            }
                        }
                    }
                    break;
                }
        }
    }

    /// <summary>
    /// 수집된 피격·적용 예정 대상 목록을 타임라인, 사이드 HUD 및 월드 캐릭터 하이라이트에 동기화합니다.
    /// </summary>
    public void ApplyTargetingHighlights(IReadOnlyList<Character> targets, Card card)
    {
        if (InvokeTimelineTargetingPreview(targets, card))
        {
            ClearFallbackWorldTargetingHighlights();
            return;
        }

        OnExternalTargetingTargetsChanged?.Invoke(targets);

        for (int i = _appliedWorldTargetingHighlights.Count - 1; i >= 0; i--)
        {
            Character prev = _appliedWorldTargetingHighlights[i];
            if (prev == null || !BattleTargetQuery.ContainsCharacter(targets, prev))
            {
                if (prev != null)
                {
                    CharacterUIController.SetTargetingHighlightFor(prev, false);
                }
                _appliedWorldTargetingHighlights.RemoveAt(i);
            }
        }

        if (targets != null)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Character next = targets[i];
                if (next != null && !next.isDead && !BattleTargetQuery.ContainsCharacter(_appliedWorldTargetingHighlights, next))
                {
                    CharacterUIController.SetTargetingHighlightFor(next, true);
                    _appliedWorldTargetingHighlights.Add(next);
                }
            }
        }
    }

    /// <summary>
    /// 모든 타깃팅 피격 예정 하이라이트(타임라인, 사이드 HUD, 3D 월드/WorldUI)와 호버 캐시를 초기화합니다.
    /// </summary>
    public static bool InvokeTimelineTargetingPreview(IReadOnlyList<Character> targets, Card card)
    {
        int count = _timelinePreviewHandlers.Count;
        if (count == 0)
        {
            return false;
        }

        bool handled = false;
        for (int i = 0; i < _timelinePreviewHandlers.Count; i++)
        {
            Func<IReadOnlyList<Character>, Card, bool> fn = _timelinePreviewHandlers[i];
            if (fn != null && fn(targets, card))
            {
                handled = true;
            }
        }
        return handled;
    }

    public void ClearTargetingHighlights()
    {
        _targetingPreviewBuffer.Clear();
        _targetingAoeCoordBuffer.Clear();
        ResetHoverCache();

        ClearDamagePreviews();
        ClearFallbackWorldTargetingHighlights();

        OnTargetingPreviewCleared?.Invoke();

        CharacterUIController.ClearAllTargetingHighlights();
    }

    /// <summary>
    /// 지정된 대상 목록에 대해 방향 보정 및 버프/디버프가 반영된 예상 피해 미리보기를 갱신합니다.
    /// </summary>
    public void UpdateDamagePreviews(Card card, IReadOnlyList<Character> targets, Vector2Int targetPosition)
    {
        for (int i = _appliedDamagePreviewTargets.Count - 1; i >= 0; i--)
        {
            Character prev = _appliedDamagePreviewTargets[i];
            if (prev == null || !BattleTargetQuery.ContainsCharacter(targets, prev))
            {
                if (prev != null)
                {
                    prev.ClearDamagePreview();
                }
                _appliedDamagePreviewTargets.RemoveAt(i);
            }
        }

        if (card == null || card.cardData == null || _controlledCharacter == null || _controlledCharacter.isDead || targets == null)
        {
            return;
        }

        for (int i = 0; i < targets.Count; i++)
        {
            Character target = targets[i];
            if (target == null || target.isDead)
            {
                continue;
            }

            if (CombatFacing.TrySimulateCardDamagePreview(_controlledCharacter, target, card, targetPosition, out DamagePreviewInfo preview))
            {
                target.UpdateDamagePreview(in preview);
                if (!BattleTargetQuery.ContainsCharacter(_appliedDamagePreviewTargets, target))
                {
                    _appliedDamagePreviewTargets.Add(target);
                }
            }
            else
            {
                target.ClearDamagePreview();
                _appliedDamagePreviewTargets.Remove(target);
            }
        }
    }

    /// <summary>
    /// 현재 표시 중인 모든 대상의 예상 피해 미리보기를 초기화합니다.
    /// </summary>
    public void ClearDamagePreviews()
    {
        _immediateHoverPreviewBuffer.Clear();

        for (int i = _appliedDamagePreviewTargets.Count - 1; i >= 0; i--)
        {
            Character c = _appliedDamagePreviewTargets[i];
            if (c != null)
            {
                c.ClearDamagePreview();
            }
        }
        _appliedDamagePreviewTargets.Clear();
    }

    /// <summary>
    /// 즉시 시전형(Directional/AreaSelf/AllEnemies/RandomEnemy) 카드 호버·선택 시 예상 피해 미리보기를 표시합니다.
    /// </summary>
    public void PreviewImmediateCardHover(Card card)
    {
        if (card == null || card.cardData == null || _controlledCharacter == null || _controlledCharacter.isDead)
        {
            ClearDamagePreviews();
            return;
        }

        TargetType targetType = card.cardData.parsedTargetType;
        if (targetType == TargetType.Self || targetType == TargetType.SingleAlly || targetType == TargetType.AllAllies)
        {
            ClearDamagePreviews();
            return;
        }

        _immediateHoverPreviewBuffer.Clear();
        Tile casterTile = _controlledCharacter.characterMove != null ? _controlledCharacter.characterMove.GetCurrentTile() : null;
        Vector2Int casterCoord = casterTile != null ? casterTile.GetCoord() : _controlledCharacter.GetGridPosition();
        LookDirection casterFacing = _controlledCharacter.characterMove != null ? _controlledCharacter.characterMove.facingDirection : LookDirection.East;

        if (targetType == TargetType.AllEnemies)
        {
            _targetQuery.CollectAllMatchingCombatants(isFriendlyTarget: false, _immediateHoverPreviewBuffer);
        }
        else if (targetType == TargetType.RandomEnemy)
        {
            _targetQuery.CollectEnemiesInRangeNonAlloc(casterTile, card.GetEffectiveMinDistance(), card.GetEffectiveMaxDistance(), _immediateHoverPreviewBuffer);
        }
        else if (targetType == TargetType.AreaSelf)
        {
            IReadOnlyList<EffectArea> effectiveAreas = card.GetEffectiveEffectAreaList();
            if (GameMap.current != null && effectiveAreas != null && effectiveAreas.Count > 0)
            {
                _targetingAoeCoordBuffer.Clear();
                CharacterFaction? casterFaction = _controlledCharacter != null ? (CharacterFaction?)_controlledCharacter.faction : null;
                GameMap.current.CalculateCardAoECoordsNonAlloc(casterCoord, casterCoord, card, casterFacing, _aoeListScratch, casterFaction);
                for (int i = 0; i < _aoeListScratch.Count; i++)
                {
                    _targetingAoeCoordBuffer.Add(_aoeListScratch[i]);
                }
                _aoeListScratch.Clear();
                _targetingAoeCoordBuffer.Add(casterCoord);
                _targetQuery.CollectCharactersInCoordsNonAlloc(_targetingAoeCoordBuffer, TargetType.SingleEnemy, _immediateHoverPreviewBuffer);
            }
            else
            {
                _targetQuery.CollectEnemiesInRangeNonAlloc(casterTile, card.GetEffectiveMinDistance(), card.GetEffectiveMaxDistance(), _immediateHoverPreviewBuffer);
            }
        }
        else if (targetType == TargetType.Directional)
        {
            if (GameMap.current != null)
            {
                _targetingAoeCoordBuffer.Clear();
                CharacterFaction? casterFaction = _controlledCharacter != null ? (CharacterFaction?)_controlledCharacter.faction : null;
                GameMap.current.CalculateCardAoECoordsNonAlloc(casterCoord, casterCoord, card, casterFacing, _aoeListScratch, casterFaction);
                if (_aoeListScratch.Count > 0)
                {
                    for (int i = 0; i < _aoeListScratch.Count; i++)
                    {
                        _targetingAoeCoordBuffer.Add(_aoeListScratch[i]);
                    }
                    _aoeListScratch.Clear();
                    _targetQuery.CollectCharactersInCoordsNonAlloc(_targetingAoeCoordBuffer, TargetType.SingleEnemy, _immediateHoverPreviewBuffer);
                }
            }
        }

        UpdateDamagePreviews(card, _immediateHoverPreviewBuffer, casterCoord);
    }

    private void ClearFallbackWorldTargetingHighlights()
    {
        for (int i = 0; i < _appliedWorldTargetingHighlights.Count; i++)
        {
            Character c = _appliedWorldTargetingHighlights[i];
            if (c != null)
            {
                CharacterUIController.SetTargetingHighlightFor(c, false);
            }
        }
        _appliedWorldTargetingHighlights.Clear();
    }
}
