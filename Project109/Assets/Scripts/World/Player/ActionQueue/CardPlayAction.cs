using System.Collections;
using System.Collections.Generic;
using CardTypes;
using UnityEngine;
using EventStructs;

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

    public CardPlayAction(Character caster, Card card, List<Character> targets, Vector2Int targetPosition) 
        : base(caster)
    {
        this.card = card;
        this.targets = targets;
        this.targetPosition = targetPosition;
    }

    public override IEnumerator ExecuteRoutine()
    {
        if (caster == null || caster.isDead || IsBattleEnded())
        {
            RestoreCasterState();
            yield break;
        }

        // 1. 카드 발동 이벤트 Payload 송출
        CardInfo info = new CardInfo(caster, targets, targetPosition, card, CardFlag.Normal);
        CombatEventDispatcher.DispatchBeforeUseCard(caster.eventBus, info);

        // 2. 캐릭터 공격/스킬 애니메이션 트리거 및 상태 전이
        caster.currentState = CharacterState.Skill;
        if (TryResolveActionFocusPosition(out Vector3 focusPos))
        {
            RequestActionCameraFocus(focusPos);
        }

        // 3. 연출을 위한 인게임 대기 (예: 투사체 날아가는 시간, 이펙트 시작 등)
        yield return _playDelays[Mathf.Clamp(BattleManager.CurrentSpeedIndex, 0, _playDelays.Length - 1)];

        // 대기 중 시전자가 사망했거나 전투가 종료되었으면 즉시 중단
        if (caster == null || caster.isDead || IsBattleEnded())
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

        // 4. 다중 비용(Stamina, HP, Gold 등) 선차감 및 실제 카드 로직 실행 (Lua 및 C#)
        if (card != null)
        {
            if (!info.cardFlags.HasFlag(CardFlag.FreeToPlay))
            {
                card.SpendCosts(caster);
            }

            if (IsBattleEnded())
            {
                RestoreCasterState();
                yield break;
            }

            AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_PLAY, 0.05f);
            Vector2Int casterCoord = caster.GetGridPosition();
            LookDirection casterFacing = caster.characterMove != null ? caster.characterMove.facingDirection : LookDirection.East;
            _castSessionId = CombatFacing.BeginCastSession(caster, card.cardData, casterCoord, casterFacing, info.targetPosition);
            card.Execute(info);
            DamageDestructiblesInRange(info);
        }

        // 카드 실행 결과로 전투가 승리/종료되었다면 이미 Dispose된 BattleDeck 조작 차단
        if (IsBattleEnded())
        {
            CompleteCastSessionIfActive(applyRotations: false);
            RestoreCasterState();
            yield break;
        }

        // 5. 사용 카드 손패에서 무덤으로 이동 처리 (플레이어의 경우에만)
        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null && caster.Equals(GameSceneManager.instance.player.character))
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

        // 6. 후처리 연출 대기 (애니메이션 마무리 동작)
        yield return _postPlayDelays[Mathf.Clamp(BattleManager.CurrentSpeedIndex, 0, _postPlayDelays.Length - 1)];

        // 돌진/도약 스킬 등으로 시전자가 이동 중이라면 이동이 완료될 때까지 안전하게 대기 (최대 3초 타임아웃 가드)
        float moveWaitElapsed = 0f;
        while (caster != null && !caster.isDead && caster.currentState == CharacterState.Move && !IsBattleEnded() && moveWaitElapsed < 3.0f)
        {
            moveWaitElapsed += Time.deltaTime;
            yield return null;
        }
        
        if (caster != null && !caster.isDead)
        {
            caster.currentState = CharacterState.Idle;
            CombatEventDispatcher.DispatchAfterUseCard(caster.eventBus, info);
        }

        // 카드/스킬 1회 시전 완료 시점에 피격 대상 시선 일괄 회전
        CompleteCastSessionIfActive(applyRotations: !IsBattleEnded());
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
        CompleteCastSessionIfActive(applyRotations: false);
        RestoreCasterState();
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
