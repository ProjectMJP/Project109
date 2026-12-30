using CardTypes;
using EventStructs;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class CardPlayAction : BattleAction
{
    private const float FallbackLungeAnticipation = 0.16f;
    private const float FallbackLungeRecover = 0.22f;
    private const float FallbackCastAnticipation = 0.18f;
    private const float FallbackCastRecover = 0.20f;
    private const float FallbackBraceAnticipation = 0.14f;
    private const float FallbackBraceRecover = 0.20f;

    private static readonly Color AoEImpactFlashColor = new Color(1.00f, 0.56f, 0.30f, 1f);
    private const float AoEWaveDelayPerDistance = 0.04f;
    private static readonly List<Vector3> _aoeWavePositionsBuffer = new List<Vector3>(32);
    private static readonly List<int> _aoeWaveDistancesBuffer = new List<int>(32);

    public Card card { get; private set; }
    public List<Character> targets { get; private set; }
    public Vector2Int targetPosition { get; private set; }
    public CharacterActionMotion.ActionMotionType LastResolvedMotionType { get; private set; } = CharacterActionMotion.ActionMotionType.None;
    public CharacterActionMotion.MotionTiming LastResolvedTiming { get; private set; }
    public int LastResolvedVfxPresetId { get; private set; } = CombatVFXPresetRegistry.NoneId;
    private int _castSessionId;
    private bool _hasResolutionScope;
    private bool _hasCommittedCost;
    public bool HasCommittedCost => _hasCommittedCost;
    private bool _hasStartedPlayCard;
    private bool _hasCommittedCardZone;
    private bool _hasStartedActionTelegraph;
    private Card _deferredDisposeCard;
    private LookDirection? _restoreFacingOnCancel;
    private CardInfo _lastCardInfo;

    public CardPlayAction(Character caster, Card card, List<Character> targets, Vector2Int targetPosition, LookDirection? restoreFacingOnCancel = null)
        : base(caster)
    {
        this.card = card;
        this.targets = targets;
        this.targetPosition = targetPosition;
        this._restoreFacingOnCancel = restoreFacingOnCancel;
    }

    public override IEnumerator ExecuteRoutine()
    {
        if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
        {
            RestoreFacingIfCanceled();
            RestoreCasterState();
            yield break;
        }

        // 1. 카드 발동 이벤트(BeforeUseCard) · 취소 검증(CardFlag.Cancel) · CanPlay 재검증 · 유효 타깃 검증 및 코스트 원자 커밋
        //    (0.4초 연출 대기 직전에 코스트를 즉시 확정 차감)
        CardInfo info = new CardInfo(caster, targets, targetPosition, card, CardFlag.Normal);
        _lastCardInfo = info;
        bool hadInitialTargets = targets != null && targets.Count > 0;
        bool abortedBeforeCast = false;

        AcquireResolutionScope();
        try
        {
            CombatEventDispatcher.DispatchBeforeUseCard(caster.eventBus, info);

            // BeforeUseCard 리스너가 CardFlag.Cancel을 설정하면 비용 미소모·손패 유지·시선 원복 상태로 즉시 중단
            if (info.HasFlag(CardFlag.Cancel))
            {
                abortedBeforeCast = true;
            }
            else if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
            {
                abortedBeforeCast = true;
            }
            else if (card != null && !CanPlayAfterBeforeUseCard(info))
            {
                abortedBeforeCast = true;
            }
            else
            {
                FilterDeadTargets();

                // 수동 대상 필수 카드에서 초기 타깃이 BeforeUseCard 도중 전원 사망하고 파괴 오브젝트도 없는 경우 비용 미소모 중단
                if (hadInitialTargets && (targets == null || targets.Count == 0) && RequiresLiveTargetUnit() && !HasLiveDestructibleAtTargetPosition())
                {
                    abortedBeforeCast = true;
                }
            }

            if (!abortedBeforeCast && card != null)
            {
                _hasCommittedCost = true;
                if (!info.cardFlags.HasFlag(CardFlag.FreeToPlay))
                {
                    card.SpendCosts(caster);
                }

                // SpendCosts 커밋 직후 hand -> resolvingZone(Limbo) 이동으로 Execute/ExtraDrawOnPlay 시 손패 상한 씹힘 차단
                TryBeginPlayCard();

                // 비용 지불(HP 자해 등) 도중 시전자가 사망하거나 기절(Stun)한 경우:
                // 이미 지불한 코스트와 시전된 카드의 버림/소멸 처리는 유지하되 카드 본문·연출·AfterUseCard는 즉시 중단
                if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
                {
                    TryResolvePlayedCardZone(info);
                    if (caster != null && caster.characterMove != null)
                    {
                        caster.characterMove.StopMoving();
                    }
                    abortedBeforeCast = true;
                }
            }
        }
        finally
        {
            ReleaseResolutionScope();
        }

        if (abortedBeforeCast)
        {
            RestoreFacingIfCanceled();
            DisposeDeferredCardIfAny();
            RestoreCasterState();
            yield break;
        }

        // 2. 캐릭터 프로시저럴 시전 모션(Anticipation → Impact → Recover) 시작 및 카메라 포커스
        caster.currentState = CharacterState.Skill;
        bool hasFocusPos = TryResolveActionFocusPosition(out Vector3 focusPos);
        if (hasFocusPos)
        {
            RequestActionCameraFocus(focusPos);
        }

        CharacterActionMotion.ActionMotionType motionType = CharacterActionMotion.ResolveMotionTypeForCard(card, caster, targetPosition);
        LastResolvedMotionType = motionType;
        CharacterActionMotion actionMotion = caster.GetComponent<CharacterActionMotion>();
        CharacterActionMotion.MotionTiming timing = actionMotion != null
            ? actionMotion.PlayActionMotion(motionType, hasFocusPos ? focusPos : (Vector3?)null)
            : ComputeFallbackTiming(motionType);
        LastResolvedTiming = timing;

        // 3. 선딜(Anticipation) 대기 — 모션 타격 정점(Impact)에 맞춰 데미지/효과 정산을 동기화합니다.
        StartEnemyActionTelegraphIfApplicable(timing.anticipationSeconds);
        yield return WaitForActionPhaseRoutine(timing.anticipationSeconds);
        CancelEnemyActionTelegraphIfActive();

        // 대기 중 시전자가 사망·기절했거나 전투가 종료되었으면 이미 커밋된 카드만 정산하고 즉시 중단
        if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
        {
            AcquireResolutionScope();
            try
            {
                TryResolvePlayedCardZone(info);
            }
            finally
            {
                ReleaseResolutionScope();
            }
            DisposeDeferredCardIfAny();
            RestoreCasterState();
            yield break;
        }

        // 대기 중 사망한 타깃 재필터링
        FilterDeadTargets();

        // 3-1. 시전 측 공용·커스텀 VFX 프리셋 결정 및 투사체(Projectile) 비행 동기화
        //      투사체는 시전자에서 타깃으로 이동한 뒤 도착 시점에 맞춰 card.Execute(데미지 정산)를 실행합니다.
        int castVfxPresetId = ResolveCastVfxPresetId(card);
        LastResolvedVfxPresetId = castVfxPresetId;
        Color? castVfxColor = (card != null && card.cardData != null && card.cardData.hasParsedVfxColor)
            ? (Color?)card.cardData.parsedVfxColor
            : null;

        if (castVfxPresetId == CombatVFXPresetRegistry.ProjectileId && CombatVFXServiceLocator.Current != null)
        {
            float projectileTravelSeconds = LaunchProjectilesForCard(info, castVfxColor, hasFocusPos, focusPos);
            if (projectileTravelSeconds > 0f)
            {
                yield return WaitForActionPhaseRoutine(projectileTravelSeconds);

                if (caster == null || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
                {
                    CancelEnemyActionTelegraphIfActive();
                    AcquireResolutionScope();
                    try
                    {
                        TryResolvePlayedCardZone(info);
                    }
                    finally
                    {
                        ReleaseResolutionScope();
                    }
                    DisposeDeferredCardIfAny();
                    RestoreCasterState();
                    yield break;
                }

                FilterDeadTargets();
            }
        }

        // 4. 정산 배리어 진입: 카드 실행 → 파괴 오브젝트 타격 → 카드 버림/소멸/완전제외/일회용 정산 → 돌진 이동 완료 대기까지
        //    승패 확정·Lua Dispose(BattleDeck/EffectManager/_cardPool)를 배리어 종료 시점으로 지연한다.
        AcquireResolutionScope();
        try
        {
            if (card != null && caster != null && !caster.isDead && !caster.IsIncapacitated() && !IsBattleEnded())
            {
                AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_PLAY, 0.05f);
                if (castVfxPresetId != CombatVFXPresetRegistry.NoneId && castVfxPresetId != CombatVFXPresetRegistry.ProjectileId)
                {
                    TriggerCastVfx(castVfxPresetId, info, castVfxColor, hasFocusPos, focusPos);
                }
                caster.BeginCardDamageTracking();
                caster.pendingJuggernautChargeInjection = caster.isJuggernautActive && Character.IsJuggernautChargeEligible(card);
                Vector2Int casterCoord = caster.GetGridPosition();
                LookDirection casterFacing = caster.characterMove != null ? caster.characterMove.facingDirection : LookDirection.East;
                _castSessionId = CombatFacing.BeginCastSession(caster, card.cardData, casterCoord, casterFacing, info.targetPosition);
                try
                {
                    card.Execute(info);
                }
                finally
                {
                    if (caster != null)
                    {
                        caster.pendingJuggernautChargeInjection = false;
                        caster.EndCardDamageTracking();
                    }
                }

                if (caster != null && !caster.isDead && !caster.IsIncapacitated())
                {
                    DamageDestructiblesInRange(info);
                    TriggerAoETileImpactsIfNeeded(info, motionType);

                    // 1회 분기 강화 공용 추가 효과 정산 (방어도/스태미나/드로우)
                    if (card.ExtraShieldOnPlay > 0)
                    {
                        caster.TakeShield(caster, card.ExtraShieldOnPlay);
                    }
                    if (card.ExtraStaminaOnPlay > 0)
                    {
                        caster.TakeStamina(caster, card.ExtraStaminaOnPlay);
                    }
                    if (card.ExtraDrawOnPlay > 0 && !IsBattleEnded())
                    {
                        BattleDeck ownerDeck = ResolveOwnerBattleDeck();
                        if (ownerDeck != null)
                        {
                            ownerDeck.DrawCards(card.ExtraDrawOnPlay);
                        }
                    }

                    // 1회 분기 강화 추가 상태이상 및 카드 인스턴스 고유 sourceId 수명형 스탯 모디파이어 정산
                    CardUpgradeExtraEffectData extraEffect = card.ExtraEffectOnPlay;
                    if (extraEffect != null && !string.IsNullOrEmpty(extraEffect.effectId) && !IsBattleEnded())
                    {
                        int stack = extraEffect.stack > 0 ? extraEffect.stack : 1;
                        caster.TakeEffect(caster, extraEffect.effectId, stack, extraEffect.duration);
                    }

                    IReadOnlyList<CardUpgradeStatModifierData> extraMods = card.ExtraStatModifiersOnPlay;
                    if (extraMods != null && extraMods.Count > 0 && !IsBattleEnded())
                    {
                        string sourceId = card.BuildUpgradeStatModifierSourceId();
                        for (int i = 0; i < extraMods.Count; i++)
                        {
                            CardUpgradeStatModifierData mod = extraMods[i];
                            if (mod == null || string.IsNullOrEmpty(mod.statKey) || Mathf.Abs(mod.value) <= 0.0001f)
                            {
                                continue;
                            }

                            if (!System.Enum.TryParse<StatModifierOp>(mod.op, ignoreCase: true, out StatModifierOp parsedOp))
                            {
                                parsedOp = StatModifierOp.Flat;
                            }
                            if (!System.Enum.TryParse<StatModifierLifetime>(mod.lifetime, ignoreCase: true, out StatModifierLifetime parsedLifetime))
                            {
                                parsedLifetime = StatModifierLifetime.DurationSeconds;
                            }

                            caster.AddOrRefreshStatModifier(
                                sourceId,
                                mod.statKey,
                                parsedOp,
                                mod.value,
                                parsedLifetime,
                                mod.duration,
                                mod.isBattleScoped);
                        }
                    }
                }
            }

            // 5. 사용 카드 손패에서 버림/소멸/완전제외/일회용 정산 (배리어 내부이므로 BattleDeck Dispose 전 안전하게 확정)
            bool shouldSpawnEchoCopy = card != null && card.IsEcho && caster != null && !caster.isDead && !IsBattleEnded();
            Card echoCopy = (shouldSpawnEchoCopy && !card.IsDisposed) ? card.Clone(caster) : null;
            TryResolvePlayedCardZone(info);

            // 5-1. 메아리(Echo) 태그: 강화 상태(수치·배율·사거리·범위)를 보존한 휘발(Ethereal) 임시 복사본 1장 생성 (Echo 제거로 무한 증식 방지)
            if (echoCopy != null)
            {
                BattleDeck ownerDeck = !IsBattleEnded() ? ResolveOwnerBattleDeck() : null;
                if (ownerDeck != null)
                {
                    echoCopy.RemoveTag("Echo");
                    echoCopy.AddTag("Ethereal");
                    ownerDeck.AddTemporaryCard(echoCopy, ignoreHandLimit: false);
                }
                else
                {
                    echoCopy.Dispose();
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
        }
        finally
        {
            // 배리어 종료: ① FIFO 반응 큐 → ② 패배 최우선 승패 판정(종료 시 일괄 Dispose) → ③ 전투 속행 시 사망 적 정리
            ReleaseResolutionScope();
        }

        // 배리어 확정 결과 전투가 종료되었으면 AfterUseCard 및 피격 회전을 생략하고 즉시 종료
        if (IsBattleEnded())
        {
            ResetCasterCardExecutionTracking();
            CompleteCastSessionIfActive(applyRotations: false);
            DisposeDeferredCardIfAny();
            RestoreCasterState();
            yield break;
        }

        // 6. 후딜(Recover) 대기 — 프로시저럴 모션 복귀 구간과 동기화
        yield return WaitForActionPhaseRoutine(timing.recoverSeconds);

        if (IsBattleEnded())
        {
            ResetCasterCardExecutionTracking();
            CompleteCastSessionIfActive(applyRotations: false);
            DisposeDeferredCardIfAny();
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
                ResetCasterCardExecutionTracking();
                ReleaseResolutionScope();
            }

            // OnAfterUseCard(예: Juggernaut 전진/밀치기)에서 발생한 강제 이동 및 시전자 대시 연출도 완료까지 대기
            if (CharacterMove.HasAnyActiveForcedMoveVisual ||
                (caster != null && caster.currentState == CharacterState.Move))
            {
                yield return WaitForActiveMovementVisualsRoutine(includeCasterMove: true);
            }
        }
        else
        {
            ResetCasterCardExecutionTracking();
            RestoreCasterState();
        }

        // 카드/스킬 1회 시전 완료 시점에 피격 대상 시선 일괄 회전 (전투 종료 시 생략)
        CompleteCastSessionIfActive(applyRotations: !IsBattleEnded());

        bool shouldEndTurnOnFinale = card != null && card.IsFinale;

        // Destroy/SingleUse 카드는 AfterUseCard 및 이동 연출이 모두 완료된 시점에 안전 해제
        DisposeDeferredCardIfAny();

        // 피날레(Finale) 태그: 카드 시전 완료 직후 즉시 턴 종료
        if (shouldEndTurnOnFinale && !IsBattleEnded() &&
            RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            BattleManager bm = RunManager.instance.battleManager;
            if (bm.currentTurnController != null && bm.currentTurnController.controlledCharacter == caster)
            {
                bm.EndTurn(bm.currentTurnController);
            }
        }
    }

    private const float MaxMovementVisualWaitSeconds = 3.0f;

    /// <summary>
    /// CharacterActionMotion 컴포넌트가 없는 경우(테스트/경량 유닛)에 사용할 배속 연동 기본 선딜·후딜 시간을 계산합니다.
    /// </summary>
    public static CharacterActionMotion.MotionTiming ComputeFallbackTiming(CharacterActionMotion.ActionMotionType motionType)
    {
        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        switch (motionType)
        {
            case CharacterActionMotion.ActionMotionType.MeleeLunge:
                return new CharacterActionMotion.MotionTiming(FallbackLungeAnticipation / battleSpeed, FallbackLungeRecover / battleSpeed);
            case CharacterActionMotion.ActionMotionType.Brace:
                return new CharacterActionMotion.MotionTiming(FallbackBraceAnticipation / battleSpeed, FallbackBraceRecover / battleSpeed);
            case CharacterActionMotion.ActionMotionType.CastHop:
            default:
                return new CharacterActionMotion.MotionTiming(FallbackCastAnticipation / battleSpeed, FallbackCastRecover / battleSpeed);
        }
    }

    private IEnumerator WaitForActionPhaseRoutine(float durationSeconds)
    {
        float remaining = Mathf.Max(0f, durationSeconds);
        while (remaining > 0f && !IsBattleEnded() && caster != null && !caster.isDead && !caster.IsIncapacitated())
        {
            remaining -= Time.deltaTime;
            yield return null;
        }
    }

    /// <summary>
    /// 카드 인스턴스(강화된 범위/사거리 반영)의 시전 측 공용·커스텀 VFX 프리셋 정수 ID를 결정합니다.
    /// </summary>
    public static int ResolveCastVfxPresetId(Card cardInstance)
    {
        if (cardInstance == null || cardInstance.cardData == null)
        {
            return CombatVFXPresetRegistry.NoneId;
        }

        return cardInstance.cardData.ResolveEffectiveVfxPresetId(
            cardInstance.GetEffectiveEffectAreaList(),
            cardInstance.GetEffectiveMaxDistance());
    }

    private float LaunchProjectilesForCard(CardInfo info, Color? colorOverride, bool hasFocusPos, Vector3 focusPos)
    {
        if (caster == null) return 0f;

        Vector3 from = caster.transform.position + Vector3.up * 0.9f;
        float maxDuration = 0f;
        bool launchedAny = false;

        if (targets != null && targets.Count > 0)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Character target = targets[i];
                if (target == null || target.isDead) continue;
                Vector3 to = target.transform.position + Vector3.up * 0.9f;
                float dur = CombatVFXServiceLocator.PlayProjectile(from, to, colorOverride);
                if (dur > maxDuration) maxDuration = dur;
                launchedAny = true;
            }
        }

        if (!launchedAny)
        {
            Vector3 to;
            if (TryGetTargetTileWorldPosition(out Vector3 tilePos))
            {
                to = tilePos + Vector3.up * 0.7f;
            }
            else if (hasFocusPos)
            {
                to = focusPos + Vector3.up * 0.7f;
            }
            else
            {
                to = from + caster.transform.forward * 2f;
            }

            maxDuration = CombatVFXServiceLocator.PlayProjectile(from, to, colorOverride);
        }

        return maxDuration;
    }

    private void TriggerCastVfx(int presetId, CardInfo info, Color? colorOverride, bool hasFocusPos, Vector3 focusPos)
    {
        if (caster == null || CombatVFXServiceLocator.Current == null) return;

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        Vector3 casterPos = caster.transform.position;

        if (presetId == CombatVFXPresetRegistry.AoEWaveId)
        {
            TriggerAoEWaveVfx(info, colorOverride);
            return;
        }

        if (presetId == CombatVFXPresetRegistry.SlashId || presetId == CombatVFXPresetRegistry.ThrustId)
        {
            Vector3 aimPos = hasFocusPos ? focusPos : (casterPos + caster.transform.forward * 1.2f);
            Vector3 dir = aimPos - casterPos;
            dir.y = 0f;
            Quaternion rot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir.normalized) : caster.transform.rotation;
            Vector3 spawnPos = Vector3.Lerp(casterPos, aimPos, 0.55f) + Vector3.up * 0.85f;
            CombatVFXRequest req = CombatVFXRequest.Create(presetId, spawnPos, rot, colorOverride, scale: 1f, speedScale: battleSpeed);
            CombatVFXServiceLocator.Play(in req);
            return;
        }

        // Heal / ShieldGain / BuffAura / DebuffMark 및 커스텀 프리셋 등 대상 중심 시전 연출
        TargetType targetType = card != null && card.cardData != null ? card.cardData.parsedTargetType : TargetType.Self;
        if (targetType == TargetType.Self || targetType == TargetType.AreaSelf || targets == null || targets.Count == 0)
        {
            CombatVFXRequest selfReq = CombatVFXRequest.Create(presetId, casterPos + Vector3.up * 0.1f, Quaternion.identity, colorOverride, scale: 1f, speedScale: battleSpeed);
            CombatVFXServiceLocator.Play(in selfReq);
            return;
        }

        for (int i = 0; i < targets.Count; i++)
        {
            Character target = targets[i];
            if (target == null || target.isDead) continue;
            CombatVFXRequest targetReq = CombatVFXRequest.Create(presetId, target.transform.position + Vector3.up * 0.1f, Quaternion.identity, colorOverride, scale: 1f, speedScale: battleSpeed);
            CombatVFXServiceLocator.Play(in targetReq);
        }
    }

    private void TriggerAoEWaveVfx(CardInfo info, Color? colorOverride)
    {
        if (GameMap.current != null && card != null && card.cardData != null)
        {
            Vector2Int originCoord = GameMap.current.GetCharacterCoordinate(caster);
            LookDirection facing = caster.characterMove != null ? caster.characterMove.facingDirection : LookDirection.East;
            CharacterFaction? casterFaction = caster != null ? (CharacterFaction?)caster.faction : null;
            List<Vector2Int> aoeCoords = GameMap.current.CalculateCardAoECoords(originCoord, info.targetPosition, card, facing, casterFaction);

            if (aoeCoords != null && aoeCoords.Count > 0)
            {
                TargetType targetType = card.cardData.parsedTargetType;
                Vector2Int centerCoord = (targetType == TargetType.AreaSelf || targetType == TargetType.Directional || targetType == TargetType.AllEnemies)
                    ? originCoord
                    : info.targetPosition;

                _aoeWavePositionsBuffer.Clear();
                _aoeWaveDistancesBuffer.Clear();

                for (int i = 0; i < aoeCoords.Count; i++)
                {
                    Tile tile = GameMap.current.GetTile(aoeCoords[i]);
                    if (tile == null) continue;
                    _aoeWavePositionsBuffer.Add(tile.transform.position);
                    _aoeWaveDistancesBuffer.Add(HexMath.Distance(centerCoord, aoeCoords[i]));
                }

                if (_aoeWavePositionsBuffer.Count > 0)
                {
                    Tile centerTile = GameMap.current.GetTile(centerCoord);
                    Vector3 centerWorld = centerTile != null ? centerTile.transform.position : _aoeWavePositionsBuffer[0];
                    CombatVFXServiceLocator.PlayAoEWave(centerWorld, _aoeWavePositionsBuffer, _aoeWaveDistancesBuffer, colorOverride, AoEWaveDelayPerDistance, scale: 1f);
                    return;
                }
            }
        }

        // 맵 좌표가 없는 경우(테스트/단일 대상 폴백) 중심 1회 파동 재생
        Vector3 fallbackPos = TryGetTargetTileWorldPosition(out Vector3 tPos)
            ? tPos
            : (TryGetLivingTargetsCentroid(out Vector3 cPos) ? cPos : caster.transform.position);
        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        CombatVFXRequest fallbackReq = CombatVFXRequest.Create(CombatVFXPresetRegistry.AoEWaveId, fallbackPos + Vector3.up * 0.08f, Quaternion.identity, colorOverride, scale: 1.15f, speedScale: battleSpeed);
        CombatVFXServiceLocator.Play(in fallbackReq);
    }

    private void TriggerAoETileImpactsIfNeeded(CardInfo info, CharacterActionMotion.ActionMotionType motionType)
    {
        if (GameMap.current == null || card == null || card.cardData == null || motionType == CharacterActionMotion.ActionMotionType.Brace)
        {
            return;
        }

        IReadOnlyList<EffectArea> effectiveAreas = card.GetEffectiveEffectAreaList();
        TargetType targetType = card.cardData.parsedTargetType;
        bool isAoECard = (effectiveAreas != null && effectiveAreas.Count > 0) ||
                         targetType == TargetType.AreaGround ||
                         targetType == TargetType.AreaSelf ||
                         targetType == TargetType.Directional;

        if (!isAoECard)
        {
            return;
        }

        Vector2Int originCoord = GameMap.current.GetCharacterCoordinate(caster);
        LookDirection facing = (caster != null && caster.characterMove != null)
            ? caster.characterMove.facingDirection
            : LookDirection.East;

        CharacterFaction? casterFaction = caster != null ? (CharacterFaction?)caster.faction : null;
        List<Vector2Int> aoeCoords = GameMap.current.CalculateCardAoECoords(originCoord, info.targetPosition, card, facing, casterFaction);
        if (aoeCoords != null && aoeCoords.Count > 0)
        {
            GameMap.current.PlayTileImpacts(aoeCoords, intensity: 0.9f, flashColor: AoEImpactFlashColor);
        }
    }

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

        float baseDmg = card.GetEffectiveValue("damage");

        if (baseDmg <= 0f) return;

        Vector2Int originCoord = GameMap.current.GetCharacterCoordinate(caster);
        LookDirection facing = (caster != null && caster.characterMove != null)
            ? caster.characterMove.facingDirection
            : LookDirection.East;

        HashSet<Vector2Int> hitCoords = new HashSet<Vector2Int>();
        CharacterFaction? casterFaction = caster != null ? (CharacterFaction?)caster.faction : null;
        var aoeCoords = GameMap.current.CalculateCardAoECoords(originCoord, info.targetPosition, card, facing, casterFaction);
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
        CancelEnemyActionTelegraphIfActive();
        if (caster != null)
        {
            CharacterActionMotion actionMotion = caster.GetComponent<CharacterActionMotion>();
            if (actionMotion != null)
            {
                actionMotion.CancelActionMotionIfNotDeath(restoreTransform: true);
            }
        }
        ResetCasterCardExecutionTracking();
        ReleaseResolutionScope();
        if (_hasStartedPlayCard && !_hasCommittedCardZone)
        {
            if (_hasCommittedCost)
            {
                TryResolvePlayedCardZone(_lastCardInfo ?? new CardInfo(caster, targets, targetPosition, card, CardFlag.Normal));
            }
            else
            {
                TryCancelPlayCard();
            }
        }
        RestoreFacingIfCanceled();
        CompleteCastSessionIfActive(applyRotations: false);
        DisposeDeferredCardIfAny();
        RestoreCasterState();
    }

    private void ResetCasterCardExecutionTracking()
    {
        if (caster != null)
        {
            caster.pendingJuggernautChargeInjection = false;
            caster.EndCardDamageTracking();
            caster.lastCardTotalDamage = 0f;
        }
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
        IReadOnlyList<EffectArea> effectiveAreas = card != null ? card.GetEffectiveEffectAreaList() : null;
        bool hasAdditionalAoE = effectiveAreas != null && effectiveAreas.Count > 0;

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

            CharacterFaction? casterFaction = caster != null ? (CharacterFaction?)caster.faction : null;
            List<Vector2Int> aoeCoords = GameMap.current.CalculateCardAoECoords(originCoord, targetPosition, card, facing, casterFaction);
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

    private void FilterDeadTargets()
    {
        if (targets == null) return;
        for (int i = targets.Count - 1; i >= 0; i--)
        {
            if (targets[i] == null || targets[i].isDead)
            {
                targets.RemoveAt(i);
            }
        }
    }

    private bool RequiresLiveTargetUnit()
    {
        if (card == null || card.cardData == null) return false;
        TargetType t = card.cardData.parsedTargetType;
        return t == TargetType.SingleEnemy || t == TargetType.SingleAlly || t == TargetType.MultiEnemy;
    }

    private bool HasLiveDestructibleAtTargetPosition()
    {
        if (GameMap.current == null) return false;
        Tile targetTile = GameMap.current.GetTile(targetPosition);
        return targetTile != null && targetTile.occupyingDestructible != null && !targetTile.occupyingDestructible.isDead;
    }

    private bool CanPlayAfterBeforeUseCard(CardInfo info)
    {
        if (card == null || caster == null) return false;
        if (info != null && info.cardFlags.HasFlag(CardFlag.FreeToPlay))
        {
            float checkStamina = Mathf.Max(caster.curStamina, card.currentCost);
            return card.TryCheckPlayableWithStamina(caster, checkStamina, out _, out _);
        }

        return card.CanPlay(caster);
    }

    private void RestoreFacingIfCanceled()
    {
        if (_hasCommittedCost || !_restoreFacingOnCancel.HasValue) return;
        if (caster != null && !caster.isDead && caster.characterMove != null)
        {
            caster.characterMove.SetFacingDirection(_restoreFacingOnCancel.Value, true);
        }
    }

    private BattleDeck ResolveOwnerBattleDeck()
    {
        if (GameSceneManager.instance != null &&
            GameSceneManager.instance.player != null &&
            caster != null &&
            caster.Equals(GameSceneManager.instance.player.character))
        {
            return GameSceneManager.instance.player.battleDeck;
        }

        return caster != null ? caster.activeBattleDeck : null;
    }

    private void TryBeginPlayCard()
    {
        if (_hasStartedPlayCard) return;
        BattleDeck battleDeck = ResolveOwnerBattleDeck();
        if (battleDeck != null && card != null && !card.IsDisposed)
        {
            _hasStartedPlayCard = battleDeck.BeginPlayCard(card);
        }
    }

    private void TryCancelPlayCard()
    {
        if (!_hasStartedPlayCard || _hasCommittedCardZone) return;
        _hasStartedPlayCard = false;
        BattleDeck battleDeck = ResolveOwnerBattleDeck();
        if (battleDeck != null && card != null && !card.IsDisposed)
        {
            battleDeck.CancelPlayCard(card);
        }
    }

    private void TryResolvePlayedCardZone(CardInfo info)
    {
        if (_hasCommittedCardZone) return;
        _hasCommittedCardZone = true;

        BattleDeck battleDeck = ResolveOwnerBattleDeck();
        if (battleDeck != null && card != null && !card.IsDisposed)
        {
            if (battleDeck.ResolvePlayedCard(card, info, deferDispose: true))
            {
                _deferredDisposeCard = card;
            }
        }
    }

    private void DisposeDeferredCardIfAny()
    {
        if (_deferredDisposeCard != null)
        {
            Card toDispose = _deferredDisposeCard;
            _deferredDisposeCard = null;
            if (!toDispose.IsDisposed)
            {
                toDispose.Dispose();
            }
        }
    }

    private void StartEnemyActionTelegraphIfApplicable(float scaledAnticipationSeconds)
    {
        if (caster == null || caster.faction != CharacterFaction.Enemy || caster.isDead || caster.IsIncapacitated() || IsBattleEnded())
        {
            return;
        }

        _hasStartedActionTelegraph = true;
        caster.NotifyActionTelegraphStarted(scaledAnticipationSeconds > 0f ? scaledAnticipationSeconds : 0f);
    }

    private void CancelEnemyActionTelegraphIfActive()
    {
        if (!_hasStartedActionTelegraph)
        {
            return;
        }

        _hasStartedActionTelegraph = false;
        if (caster != null)
        {
            caster.NotifyActionTelegraphCanceled();
        }
    }

    private void RestoreCasterState()
    {
        CancelEnemyActionTelegraphIfActive();
        if (caster != null && !caster.isDead && caster.currentState != CharacterState.Idle)
        {
            caster.currentState = CharacterState.Idle;
        }
    }
}
