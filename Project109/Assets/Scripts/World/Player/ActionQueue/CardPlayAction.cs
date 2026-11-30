using CardTypes;
using EventStructs;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class CardPlayAction : BattleAction
{
    private static readonly WaitForSeconds[] _playDelays = CreateScaledDelays(0.4f);
    private static readonly WaitForSeconds[] _postPlayDelays = CreateScaledDelays(0.3f);

    private static WaitForSeconds[] CreateScaledDelays(float baseSeconds)
    {
        float[] steps = BattleManager.SpeedSteps;
        WaitForSeconds[] delays = new WaitForSeconds[steps.Length];
        for (int i = 0; i < steps.Length; i++)
        {
            delays[i] = new WaitForSeconds(baseSeconds / Mathf.Max(0.1f, steps[i]));
        }
        return delays;
    }

    public Card card { get; private set; }
    public List<Character> targets { get; private set; }
    public Vector2Int targetPosition { get; private set; }
    private int _castSessionId;
    private bool _hasResolutionScope;

    public CardPlayAction(Character caster, Card card, List<Character> targets, Vector2Int targetPosition)
        : base(caster)
    {
        this.card = card;
        this.targets = targets;
        this.targetPosition = targetPosition;
    }

    public override IEnumerator ExecuteRoutine()
    {
        if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
        {
            RestoreCasterState();
            yield break;
        }

        // 1. 카드 발동 이벤트 Payload 송출 (정산 배리어 보호)
        CardInfo info = new CardInfo(caster, targets, targetPosition, card, CardFlag.Normal);
        AcquireResolutionScope();
        try
        {
            CombatEventDispatcher.DispatchBeforeUseCard(caster.eventBus, info);
        }
        finally
        {
            ReleaseResolutionScope();
        }

        if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
        {
            RestoreCasterState();
            yield break;
        }

        // 2. 캐릭터 공격/스킬 애니메이션 트리거 및 상태 전이
        caster.currentState = CharacterState.Skill;
        if (TryResolveActionFocusPosition(out Vector3 focusPos))
        {
            RequestActionCameraFocus(focusPos);
        }

        // 3. 연출을 위한 인게임 대기 (예: 투사체 날아가는 시간, 이펙트 시작 등)
        yield return _playDelays[Mathf.Clamp(BattleManager.CurrentSpeedIndex, 0, _playDelays.Length - 1)];

        // 대기 중 시전자가 사망·기절했거나 전투가 종료되었으면 즉시 중단
        if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
        {
            RestoreCasterState();
            yield break;
        }

        // 사망한 타겟 필터링
        if (targets != null)
        {
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                if (targets[i] == null || targets[i].isDead)
                {
                    targets.RemoveAt(i);
                }
            }
        }

        // 4. 정산 배리어 진입: 비용 차감 → 카드 실행 → 카드 버림/소멸 → 돌진 이동 완료 대기까지
        //    승패 확정·Lua Dispose(BattleDeck/EffectManager/_cardPool)를 배리어 종료 시점으로 지연한다.
        AcquireResolutionScope();

        if (card != null)
        {
            if (!info.cardFlags.HasFlag(CardFlag.FreeToPlay))
            {
                card.SpendCosts(caster);
            }

            // 비용 지불 도중 시전자가 사망하거나 기절(Stun)한 경우 카드 본문 실행은 차단하되,
            // 이미 지불한 코스트 및 아래 5단계의 시전 카드 버림/소멸은 유지한다.
            if (caster != null && !caster.isDead && !caster.IsIncapacitated() && !IsBattleEnded())
            {
                AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_PLAY, 0.05f);
                Vector2Int casterCoord = caster.GetGridPosition();
                LookDirection casterFacing = caster.characterMove != null ? caster.characterMove.facingDirection : LookDirection.East;
                _castSessionId = CombatFacing.BeginCastSession(caster, card.cardData, casterCoord, casterFacing, info.targetPosition);
                card.Execute(info);

                if (caster != null && !caster.isDead && !caster.IsIncapacitated())
                {
                    DamageDestructiblesInRange(info);
                }
            }
        }

        // 5. 사용 카드 손패에서 무덤/소멸로 이동 처리 (배리어 내부이므로 BattleDeck Dispose 전 안전하게 확정)
        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null && caster != null && caster.Equals(GameSceneManager.instance.player.character))
        {
            var battleDeck = GameSceneManager.instance.player.battleDeck;
            if (battleDeck != null)
            {
                if (card != null && !card.IsDisposed && !info.cardFlags.HasFlag(CardFlag.NoDiscard))
                {
                    bool isExhaustCard = card.isExhaustOnPlay || info.cardFlags.HasFlag(CardFlag.Exhaust);

                    if (!info.cardFlags.HasFlag(CardFlag.NoExhaust) && isExhaustCard)
                    {
                        battleDeck.ExhaustCard(card, info);
                    }
                    else
                    {
                        battleDeck.DiscardCard(card, info);
                    }
                }
            }
        }

        // 시전 도중 사망/기절 시 시전자의 진행 중인 후속 이동 즉시 차단
        if (caster != null && (caster.isDead || caster.IsIncapacitated()) && caster.characterMove != null)
        {
            caster.characterMove.StopMoving();
        }

        // 시전자(돌진/도약 등) 및 강제 이동 중인 모든 대상의 3D 시각 연출이 완료될 때까지 대기 (최대 3초 타임아웃 가드)
        yield return WaitForActiveMovementVisualsRoutine(includeCasterMove: true);

        if (caster != null && (caster.isDead || caster.IsIncapacitated()) && caster.characterMove != null)
        {
            caster.characterMove.StopMoving();
        }

        // 배리어 종료: ① FIFO 반응 큐 → ② 패배 최우선 승패 판정(종료 시 일괄 Dispose) → ③ 전투 속행 시 사망 적 정리
        ReleaseResolutionScope();

        // 배리어 확정 결과 전투가 종료되었으면 AfterUseCard 및 피격 회전을 생략하고 즉시 종료
        if (IsBattleEnded())
        {
            CompleteCastSessionIfActive(applyRotations: false);
            RestoreCasterState();
            yield break;
        }

        // 6. 후처리 연출 대기 (애니메이션 마무리 동작)
        yield return _postPlayDelays[Mathf.Clamp(BattleManager.CurrentSpeedIndex, 0, _postPlayDelays.Length - 1)];

        if (IsBattleEnded())
        {
            CompleteCastSessionIfActive(applyRotations: false);
            RestoreCasterState();
            yield break;
        }

        // 시전자가 생존해 있고 행동 불가(Stun)가 아닐 때만 AfterUseCard 발행
        if (caster != null && !caster.isDead && !caster.IsIncapacitated())
        {
            caster.currentState = CharacterState.Idle;
            AcquireResolutionScope();
            try
            {
                CombatEventDispatcher.DispatchAfterUseCard(caster.eventBus, info);
            }
            finally
            {
                ReleaseResolutionScope();
            }

            // OnAfterUseCard(예: Juggernaut 전진/밀치기)에서 발생한 강제 이동 연출도 완료까지 대기
            if (CharacterMove.HasAnyActiveForcedMoveVisual)
            {
                yield return WaitForActiveMovementVisualsRoutine(includeCasterMove: false);
            }
        }
        else
        {
            RestoreCasterState();
        }

        // 카드/스킬 1회 시전 완료 시점에 피격 대상 시선 일괄 회전 (전투 종료 시 생략)
        CompleteCastSessionIfActive(applyRotations: !IsBattleEnded());
    }

    private const float MaxMovementVisualWaitSeconds = 3.0f;

    private IEnumerator WaitForActiveMovementVisualsRoutine(bool includeCasterMove)
    {
        float moveWaitElapsed = 0f;
        while (!IsBattleEnded() && moveWaitElapsed < MaxMovementVisualWaitSeconds)
        {
            bool casterStillMoving = includeCasterMove &&
                                     caster != null &&
                                     !caster.isDead &&
                                     !caster.IsIncapacitated() &&
                                     caster.currentState == CharacterState.Move;
            bool anyForcedMoveActive = CharacterMove.HasAnyActiveForcedMoveVisual;

            if (!casterStillMoving && !anyForcedMoveActive)
            {
                yield break;
            }

            moveWaitElapsed += Time.deltaTime;
            yield return null;
        }
    }

    private void DamageDestructiblesInRange(CardInfo info)
    {
        if (GameMap.current == null || card == null || card.cardData == null) return;

        float baseDmg = 0f;
        if (card.cardData.baseValues != null && card.cardData.baseValues.TryGetValue("damage", out float dmgVal))
        {
            baseDmg = dmgVal;
        }

        if (baseDmg <= 0f) return;

        Vector2Int originCoord = GameMap.current.GetCharacterCoordinate(caster);
        LookDirection facing = (caster != null && caster.characterMove != null)
            ? caster.characterMove.facingDirection
            : LookDirection.East;

        HashSet<Vector2Int> hitCoords = new HashSet<Vector2Int>();
        var aoeCoords = GameMap.current.CalculateCardAoECoords(originCoord, info.targetPosition, card.cardData, facing);
        if (aoeCoords != null && aoeCoords.Count > 0)
        {
            for (int i = 0; i < aoeCoords.Count; i++)
            {
                hitCoords.Add(aoeCoords[i]);
            }
        }
        else
        {
            hitCoords.Add(info.targetPosition);
        }

        foreach (var coord in hitCoords)
        {
            Tile tile = GameMap.current.GetTile(coord);
            if (tile != null && tile.occupyingDestructible != null && !tile.occupyingDestructible.isDead)
            {
                DamageInfo objDmg = new DamageInfo(caster, null, baseDmg, DamageFlag.Normal);
                tile.occupyingDestructible.TakeDamage(objDmg);
            }
        }
    }

    public override void OnCanceled()
    {
        base.OnCanceled();
        ReleaseResolutionScope();
        CompleteCastSessionIfActive(applyRotations: false);
        RestoreCasterState();
    }

    private void AcquireResolutionScope()
    {
        if (_hasResolutionScope) return;
        _hasResolutionScope = true;
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            RunManager.instance.battleManager.BeginResolutionScope();
        }
        else
        {
            CombatResolutionBarrier.BeginScope();
        }
    }

    private void ReleaseResolutionScope()
    {
        if (!_hasResolutionScope) return;
        _hasResolutionScope = false;
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            RunManager.instance.battleManager.EndResolutionScope();
        }
        else
        {
            CombatResolutionBarrier.EndScope();
        }
    }

    private void CompleteCastSessionIfActive(bool applyRotations)
    {
        if (_castSessionId != 0)
        {
            int sessionId = _castSessionId;
            _castSessionId = 0;
            CombatFacing.CompleteCastSession(sessionId, applyRotations);
        }
    }

    private bool IsBattleEnded()
    {
        if (RunManager.instance == null || RunManager.instance.battleManager == null)
        {
            return true;
        }

        BattleState state = RunManager.instance.battleManager.battleState;
        return state == BattleState.BattleEnd || state == BattleState.None;
    }

    /// <summary>
    /// 카드/스킬 시전 시 카메라가 포커싱할 월드 목표 좌표(단일 타깃, AoE 중심, 다중 타깃 무게중심, 또는 시전자)를 계산합니다.
    /// </summary>
    public bool TryResolveActionFocusPosition(out Vector3 focusWorldPos)
    {
        if (caster == null)
        {
            focusWorldPos = default;
            return false;
        }

        TargetType targetType = (card != null && card.cardData != null)
            ? card.cardData.parsedTargetType
            : TargetType.SingleEnemy;
        bool hasAdditionalAoE = card != null &&
                                card.cardData != null &&
                                card.cardData.additionalEffectAreaList != null &&
                                card.cardData.additionalEffectAreaList.Count > 0;

        if (targetType == TargetType.Self || targetType == TargetType.AreaSelf)
        {
            focusWorldPos = caster.transform.position;
            return true;
        }

        if (targetType == TargetType.AreaGround ||
            ((targetType == TargetType.SingleEnemy || targetType == TargetType.SingleAlly) && hasAdditionalAoE))
        {
            if (TryGetAoECenterWorldPosition(out focusWorldPos))
            {
                return true;
            }

            if (TryGetTargetTileWorldPosition(out focusWorldPos))
            {
                return true;
            }

            if (TryGetLivingTargetsCentroid(out focusWorldPos))
            {
                return true;
            }

            focusWorldPos = caster.transform.position;
            return true;
        }

        if (targetType == TargetType.SingleEnemy || targetType == TargetType.SingleAlly)
        {
            if (TryGetFirstLivingTargetWorldPosition(out focusWorldPos))
            {
                return true;
            }

            if (TryGetTargetTileWorldPosition(out focusWorldPos))
            {
                return true;
            }

            focusWorldPos = caster.transform.position;
            return true;
        }

        if (targetType == TargetType.MultiEnemy ||
            targetType == TargetType.AllEnemies ||
            targetType == TargetType.AllAllies ||
            targetType == TargetType.RandomEnemy)
        {
            if (TryGetLivingTargetsCentroid(out focusWorldPos))
            {
                return true;
            }

            if (TryGetTargetTileWorldPosition(out focusWorldPos))
            {
                return true;
            }

            focusWorldPos = caster.transform.position;
            return true;
        }

        if (targetType == TargetType.Directional)
        {
            if (TryGetLivingTargetsCentroid(out focusWorldPos))
            {
                return true;
            }

            if (TryGetAoECenterWorldPosition(out focusWorldPos))
            {
                return true;
            }

            focusWorldPos = caster.transform.position;
            return true;
        }

        if (TryGetLivingTargetsCentroid(out focusWorldPos))
        {
            return true;
        }

        if (TryGetTargetTileWorldPosition(out focusWorldPos))
        {
            return true;
        }

        focusWorldPos = caster.transform.position;
        return true;
    }

    private static void RequestActionCameraFocus(Vector3 focusWorldPos)
    {
        bool focusedViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraFocus(focusWorldPos);
        if (!focusedViaInput && CameraController.instance != null)
        {
            CameraController.instance.FocusOnPosition(focusWorldPos);
        }
    }

    private bool TryGetFirstLivingTargetWorldPosition(out Vector3 worldPos)
    {
        if (targets != null)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Character target = targets[i];
                if (target != null && !target.isDead)
                {
                    worldPos = target.transform.position;
                    return true;
                }
            }
        }

        worldPos = default;
        return false;
    }

    private bool TryGetLivingTargetsCentroid(out Vector3 worldPos)
    {
        if (targets != null)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Character target = targets[i];
                if (target != null && !target.isDead)
                {
                    sum += target.transform.position;
                    count++;
                }
            }

            if (count > 0)
            {
                worldPos = sum / count;
                return true;
            }
        }

        worldPos = default;
        return false;
    }

    private bool TryGetTargetTileWorldPosition(out Vector3 worldPos)
    {
        if (GameMap.current != null)
        {
            Tile targetTile = GameMap.current.GetTile(targetPosition);
            if (targetTile != null)
            {
                worldPos = targetTile.transform.position;
                return true;
            }
        }

        worldPos = default;
        return false;
    }

    private bool TryGetAoECenterWorldPosition(out Vector3 worldPos)
    {
        if (GameMap.current != null && card != null && card.cardData != null && caster != null)
        {
            Vector2Int originCoord = caster.GetGridPosition();
            LookDirection facing = caster.characterMove != null
                ? caster.characterMove.facingDirection
                : LookDirection.East;

            List<Vector2Int> aoeCoords = GameMap.current.CalculateCardAoECoords(originCoord, targetPosition, card.cardData, facing);
            if (aoeCoords != null && aoeCoords.Count > 0)
            {
                Vector3 sum = Vector3.zero;
                int count = 0;
                for (int i = 0; i < aoeCoords.Count; i++)
                {
                    Tile tile = GameMap.current.GetTile(aoeCoords[i]);
                    if (tile != null)
                    {
                        sum += tile.transform.position;
                        count++;
                    }
                }

                if (count > 0)
                {
                    worldPos = sum / count;
                    return true;
                }
            }
        }

        worldPos = default;
        return false;
    }

    private void RestoreCasterState()
    {
        if (caster != null && !caster.isDead && caster.currentState != CharacterState.Idle)
        {
            caster.currentState = CharacterState.Idle;
        }
    }
}
