using EventStructs;
using LitMotion;
using LitMotion.Extensions;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 진정한 의미의 '캐릭터 이동 실행' 로직 클래스입니다.
/// 플레이어와 적(Enemy) 모두 이 클래스를 소유(has-a)하여 코루틴 이동을 수행합니다.
/// </summary>
public class CharacterMove
{
    private LookDirection _facingDirection = LookDirection.East;
    public LookDirection facingDirection => _facingDirection;

    public Character character { private set; get; }

    public event Action<Character, Tile, Tile> OnTileChanged;
    public event Action<Character, LookDirection, LookDirection> OnFacingDirectionChanged;

    protected Tile currentTile;
    private Tile _lastUnoccupiedSafeTile;
    public float moveSpeed = 5f;
    public float turnSpeed = 600f;
    public MoverCapability capabilities = MoverCapability.None;

    // 아군 통과 시 비켜서기(Sidestep) 오프셋 LitMotion 상태
    private MotionHandle _sidestepMotionHandle;
    private Transform _cachedSidestepModelTransform;
    private Vector3 _sidestepRestLocalPos;
    private bool _hasCachedSidestepRestPos;

    public CharacterMove(Character character)
    {
        this.character = character;
    }

    public void SetCurrentTile(Tile newTile, bool triggerTileHazards = false, MoveFlag moveFlags = MoveFlag.Normal)
    {
        Tile previousTile = currentTile;
        bool tileChanged = newTile != previousTile;
        bool isTeleport = moveFlags.HasFlag(MoveFlag.Teleport);

        // 스텝 진입 전 이미 보유 중이던 출혈(Bleeding)만 스냅샷 (이번 스텝 함정에서 새로 얻은 출혈 소급 방지)
        Effect preExistingBleeding = (triggerTileHazards && tileChanged && !isTeleport &&
                                      this.character != null && !this.character.isDead &&
                                      this.character.effectManager != null)
            ? this.character.effectManager.GetEffect("Bleeding")
            : null;

        bool isPassThroughAlly = newTile != null &&
                                 this.character != null &&
                                 newTile.occupyingCharacter != null &&
                                 newTile.occupyingCharacter != this.character &&
                                 !newTile.occupyingCharacter.isDead &&
                                 this.character.IsFriendlyTo(newTile.occupyingCharacter);

        if (previousTile != null && previousTile.occupyingCharacter == this.character)
        {
            previousTile.occupyingCharacter = null;
        }

        currentTile = newTile;

        if (currentTile != null && this.character != null && !this.character.isDead && !isPassThroughAlly)
        {
            currentTile.occupyingCharacter = this.character;
            _lastUnoccupiedSafeTile = currentTile;
        }

        if (triggerTileHazards && tileChanged)
        {
            // 타일 1칸 스텝 정산 순서: Exit → 기존 출혈(Teleport 제외) → 사망 시 중단 → 함정 → 장판(FIFO)
            CombatResolutionBarrier.BeginScope();
            try
            {
                if (previousTile != null)
                {
                    previousTile.NotifyUnitExited(this.character);
                }

                if (preExistingBleeding != null && preExistingBleeding.currentStack > 0 &&
                    this.character != null && !this.character.isDead)
                {
                    preExistingBleeding.OnMoveStep();
                }

                if (newTile != null && this.character != null && !this.character.isDead)
                {
                    newTile.NotifyUnitEntered(this.character);
                }
            }
            finally
            {
                CombatResolutionBarrier.EndScope();
            }
        }

        if (tileChanged)
        {
            OnTileChanged?.Invoke(this.character, previousTile, newTile);
        }
    }

    /// <summary>
    /// 1칸 스텝 이동을 논리적으로 확정하고 출혈(기존 보유분) → 함정 → 장판(FIFO)을 정산합니다.
    /// 이동 스태미나 차감이 활성화된 경우 진입 직전 단가만큼 실제 이동한 1칸만 스태미나에서 차감하며,
    /// 스태미나 부족·사망·기절·속박·고정(자발 이동)으로 중단해야 하면 false를 반환합니다.
    /// </summary>
    public bool StepToTile(Tile nextTile, MoveFlag moveFlags = MoveFlag.Normal, bool triggerTileHazards = true, bool consumeMoveStamina = false)
    {
        if (this.character == null || this.character.isDead || nextTile == null)
        {
            return false;
        }

        bool isForced = moveFlags.HasFlag(MoveFlag.Forced);
        bool tileChanged = nextTile != currentTile;
        int stepStaminaCost = 0;

        if (consumeMoveStamina && tileChanged)
        {
            if (!isForced && (this.character.IsVoluntaryMoveBlocked() || !this.character.CanAffordMoveSteps(1)))
            {
                return false;
            }
            stepStaminaCost = this.character.CurrentMoveStaminaCost;
        }

        SetCurrentTile(nextTile, triggerTileHazards: triggerTileHazards, moveFlags: moveFlags);

        if (consumeMoveStamina && tileChanged && stepStaminaCost > 0 && this.character != null && !this.character.isDead)
        {
            this.character.SpendStamina(this.character, stepStaminaCost, StaminaFlag.Normal);
        }

        if (this.character == null || this.character.isDead)
        {
            return false;
        }

        if (!isForced && (this.character.IsIncapacitated() || this.character.IsRooted() || this.character.IsAnchored() ||
            (consumeMoveStamina && this.character.isJuggernautActive)))
        {
            RestoreToLastUnoccupiedSafeTileIfPassingThroughAlly();
            return false;
        }

        return true;
    }

    private void RestoreToLastUnoccupiedSafeTileIfPassingThroughAlly()
    {
        // 아군 점유 타일을 통과하던 도중 CC(Root/Stun) 또는 스태미나 부족으로 중단되면 직전 비점유 안전 타일로 점유를 복구해 중복 점유를 방지한다.
        if (currentTile != null && currentTile.occupyingCharacter != this.character &&
            _lastUnoccupiedSafeTile != null && _lastUnoccupiedSafeTile.occupyingCharacter == null)
        {
            currentTile = _lastUnoccupiedSafeTile;
            currentTile.occupyingCharacter = this.character;
            Vector3 safePos = currentTile.transform.position;
            this.character.transform.position = new Vector3(safePos.x, this.character.transform.position.y, safePos.z);
        }
    }

    /// <summary>
    /// 순간이동(MoveFlag.Teleport)을 동기 실행합니다.
    /// 중간 타일 및 출혈 이동 피해를 면제하고 도착 타일의 함정·장판만 발동하며, 명시 시선이 없으면 기존 시선을 유지합니다.
    /// </summary>
    public bool TeleportToTile(Tile destinationTile, LookDirection? explicitFacing = null)
    {
        if (this.character == null || this.character.isDead || destinationTile == null)
        {
            return false;
        }

        Vector2Int fromCoord = currentTile != null ? currentTile.GetCoord() : Vector2Int.zero;
        Vector2Int toCoord = destinationTile.GetCoord();

        CombatResolutionBarrier.BeginScope();
        try
        {
            MoveInfo beforeInfo = new MoveInfo(this.character, fromCoord, toCoord, MoveFlag.Teleport);
            CombatEventDispatcher.DispatchBeforeMove(this.character.eventBus, ref beforeInfo);
            if (beforeInfo.isCanceled || this.character == null || this.character.isDead)
            {
                return false;
            }

            Vector3 destPos = destinationTile.transform.position;
            this.character.transform.position = new Vector3(destPos.x, this.character.transform.position.y, destPos.z);

            if (explicitFacing.HasValue)
            {
                SetFacingDirection(explicitFacing.Value, true);
            }

            SetCurrentTile(destinationTile, triggerTileHazards: true, moveFlags: MoveFlag.Teleport);

            if (this.character != null && !this.character.isDead)
            {
                Vector2Int finalCoord = currentTile != null ? currentTile.GetCoord() : toCoord;
                MoveInfo afterInfo = new MoveInfo(this.character, fromCoord, finalCoord, MoveFlag.Teleport);
                CombatEventDispatcher.DispatchAfterMove(this.character.eventBus, afterInfo);
            }
        }
        finally
        {
            CombatResolutionBarrier.EndScope();
        }

        return this.character != null && !this.character.isDead;
    }

    public Tile GetCurrentTile()
    {
        return currentTile;
    }

    /// <summary>
    /// 캐릭터가 바라보는 방향을 설정하고, 필요 시 실제 3D 회전(rotation)도 업데이트합니다.
    /// 방향이 실제로 변경된 경우 OnFacingDirectionChanged 이벤트를 발행합니다.
    /// </summary>
    public void SetFacingDirection(LookDirection direction, bool updateRotation = true)
    {
        LookDirection previousDirection = _facingDirection;
        bool directionChanged = previousDirection != direction;
        _facingDirection = direction;
        if (updateRotation && character != null)
        {
            Vector3 forward = GetVectorFromDirection(direction);
            if (forward != Vector3.zero)
            {
                character.transform.rotation = Quaternion.LookRotation(forward);
            }
        }

        if (directionChanged)
        {
            OnFacingDirectionChanged?.Invoke(character, previousDirection, direction);
        }
    }

    /// <summary>
    /// 특정 타일이 있는 방향을 향해 캐릭터를 즉시 회전시킵니다. (가장 가까운 6방향 육각 축으로 스냅)
    /// </summary>
    public void LookAtTile(Tile targetTile)
    {
        if (targetTile == null) return;
        Vector3 diff = targetTile.transform.position - character.transform.position;
        if (diff != Vector3.zero)
        {
            LookDirection targetDir = GetDirectionFromVector(diff);
            SetFacingDirection(targetDir, true);
        }
    }

    /// <summary>
    /// 방향(LookDirection)에 매핑되는 3D 단위 벡터를 반환합니다.
    /// </summary>
    public static Vector3 GetVectorFromDirection(LookDirection direction)
    {
        return HexMath.DirectionToWorldVector(direction);
    }

    /// <summary>
    /// 3D 방향 벡터(X-Z 평면 기준)를 기반으로 가장 가까운 6방향 LookDirection을 반환합니다.
    /// </summary>
    public static LookDirection GetDirectionFromVector(Vector3 direction)
    {
        return HexMath.WorldVectorToDirection(direction, LookDirection.East);
    }


    /// <summary>
    /// 계산된 경로(movePath)를 기반으로 실제 이동을 수행합니다.
    /// </summary>
    private Coroutine activeMoveCoroutine;
    private Action _pendingForcedMoveCompleteCallback;
    private bool _isTrackingCameraFollow;
    private static bool _holdForcedMoveVisualInEditMode;

    private static readonly HashSet<CharacterMove> _activeForcedMoveVisuals = new HashSet<CharacterMove>();
    private static readonly List<CharacterMove> _pruneVisualBuffer = new List<CharacterMove>();

    /// <summary>이 캐릭터가 강제 이동 3D 시각 보간 연출을 진행 중인지 여부</summary>
    public bool IsForcedMoveVisualActive { get; private set; }

    /// <summary>강제 이동 시각 연출 완료 시 실행될 보류 콜백이 존재하는지 여부</summary>
    public bool HasPendingForcedMoveCallback => _pendingForcedMoveCompleteCallback != null;

    /// <summary>전장에서 강제 이동 3D 시각 연출을 진행 중인 유닛이 하나라도 있는지 여부</summary>
    public static bool HasAnyActiveForcedMoveVisual
    {
        get
        {
            if (_activeForcedMoveVisuals.Count == 0) return false;

            _pruneVisualBuffer.Clear();
            foreach (CharacterMove mover in _activeForcedMoveVisuals)
            {
                if (mover == null || mover.character == null || !mover.IsForcedMoveVisualActive)
                {
                    _pruneVisualBuffer.Add(mover);
                }
            }

            for (int i = 0; i < _pruneVisualBuffer.Count; i++)
            {
                _activeForcedMoveVisuals.Remove(_pruneVisualBuffer[i]);
            }
            _pruneVisualBuffer.Clear();

            return _activeForcedMoveVisuals.Count > 0;
        }
    }

    /// <summary>활성 중인 모든 강제 이동 3D 시각 연출을 정지하고 최종 타일 좌표로 스냅합니다.</summary>
    public static void StopAllActiveForcedMoveVisuals(bool flushPendingCallbacks = true)
    {
        if (_activeForcedMoveVisuals.Count == 0) return;

        _pruneVisualBuffer.Clear();
        foreach (CharacterMove mover in _activeForcedMoveVisuals)
        {
            _pruneVisualBuffer.Add(mover);
        }
        _activeForcedMoveVisuals.Clear();

        for (int i = 0; i < _pruneVisualBuffer.Count; i++)
        {
            CharacterMove mover = _pruneVisualBuffer[i];
            if (mover != null)
            {
                mover.StopMoving(flushPendingCallbacks);
            }
        }
        _pruneVisualBuffer.Clear();
    }

    private void FlushPendingForcedMoveCallback()
    {
        Action pending = _pendingForcedMoveCompleteCallback;
        _pendingForcedMoveCompleteCallback = null;
        pending?.Invoke();
    }

    private void ClearPendingForcedMoveCallback()
    {
        _pendingForcedMoveCompleteCallback = null;
    }

    private void RequestCameraFollowStart()
    {
        if (this.character == null)
        {
            return;
        }

        bool handledViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraFollow(this.character.transform);
        if (!handledViaInput && CameraController.instance != null)
        {
            CameraController.instance.StartFollow(this.character.transform);
        }
    }

    private void ReleaseCameraFollowIfOwned()
    {
        if (!_isTrackingCameraFollow)
        {
            return;
        }

        _isTrackingCameraFollow = false;
        if (this.character == null)
        {
            return;
        }

        bool handledViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraStopFollow(this.character.transform);
        if (!handledViaInput && CameraController.instance != null)
        {
            CameraController.instance.StopFollow(this.character.transform);
        }
    }

    /// <summary>
    /// 현재 진행 중인 이동 코루틴을 강제 정지하고 캐릭터 상태를 복구합니다.
    /// 전투 종료, 행동 취소, 피격/사망 인터럽트 시 호출됩니다.
    /// </summary>
    public void StopMoving(bool flushPendingForcedMoveCallback = true)
    {
        if (activeMoveCoroutine != null && this.character != null)
        {
            this.character.StopCoroutine(activeMoveCoroutine);
            activeMoveCoroutine = null;
        }

        IsForcedMoveVisualActive = false;
        _activeForcedMoveVisuals.Remove(this);
        CancelSidestepOffset();
        ReleaseCameraFollowIfOwned();

        if (this.character != null)
        {
            if (!this.character.isDead && this.character.currentState == CharacterState.Move)
            {
                this.character.currentState = CharacterState.Idle;
            }

            if (currentTile != null)
            {
                Vector3 tilePos = currentTile.transform.position;
                this.character.transform.position = new Vector3(tilePos.x, this.character.transform.position.y, tilePos.z);
            }

            if (!this.character.isDead)
            {
                SetFacingDirection(_facingDirection, true);
            }
        }

        if (flushPendingForcedMoveCallback)
        {
            FlushPendingForcedMoveCallback();
        }
        else
        {
            ClearPendingForcedMoveCallback();
        }
    }

    /// <summary>
    /// 아군 유닛이 내 타일을 경유 통과할 때 자식 모델 루트를 수평 직교 방향으로 잠시 비켜섰다가 원위치로 복귀시킵니다.
    /// (EditMode 또는 자식 모델이 없는 테스트 오브젝트에서는 안전하게 생략됩니다.)
    /// </summary>
    public void PlaySidestepOffset(Vector3 moverTravelWorldDir, float duration = 0.35f)
    {
        if (!Application.isPlaying || this.character == null || this.character.isDead) return;

        // 행동/사망 모션 또는 피격 휘청거림 활성 중에는 기준 포즈 오염 및 트윈 경합을 막기 위해 비켜서기를 생략합니다.
        CharacterActionMotion actionMotion = this.character.GetComponent<CharacterActionMotion>();
        if (actionMotion != null && (actionMotion.IsMotionActive || actionMotion.IsPlayingDeathMotion))
        {
            return;
        }

        CharacterHitFeedback hitFeedback = this.character.GetComponent<CharacterHitFeedback>();
        if (hitFeedback != null && hitFeedback.IsStaggerActive)
        {
            return;
        }

        Transform modelTransform = null;
        if (actionMotion != null && actionMotion.VisualTarget != null)
        {
            modelTransform = actionMotion.VisualTarget;
        }
        else if (hitFeedback != null && hitFeedback.VisualTarget != null)
        {
            modelTransform = hitFeedback.VisualTarget;
        }
        else if (this.character.transform.childCount > 0)
        {
            modelTransform = this.character.transform.GetChild(0);
        }

        if (modelTransform == null) return;

        if (!_hasCachedSidestepRestPos || _cachedSidestepModelTransform != modelTransform)
        {
            _cachedSidestepModelTransform = modelTransform;
            _sidestepRestLocalPos = modelTransform.localPosition;
            _hasCachedSidestepRestPos = true;
        }

        CancelSidestepOffset();

        Vector3 flatDir = new Vector3(moverTravelWorldDir.x, 0f, moverTravelWorldDir.z);
        Vector3 sideWorld = flatDir.sqrMagnitude > 0.0001f
            ? Vector3.Cross(Vector3.up, flatDir.normalized)
            : Vector3.right;
        Vector3 localSide = this.character.transform.InverseTransformDirection(sideWorld);
        localSide.y = 0f;
        Vector3 localOffset = (localSide.sqrMagnitude > 0.0001f ? localSide.normalized : Vector3.right) * 0.45f;

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        float halfDuration = Mathf.Max(0.05f, (duration * 0.5f) / battleSpeed);

        _sidestepMotionHandle = LMotion.Create(_sidestepRestLocalPos, _sidestepRestLocalPos + localOffset, halfDuration)
            .WithLoops(2, LoopType.Yoyo)
            .WithEase(Ease.OutQuad)
            .BindToLocalPosition(modelTransform);
    }

    /// <summary>
    /// 진행 중인 비켜서기 오프셋 트윈을 중단하고 모델 로컬 좌표를 원위치로 복구합니다.
    /// </summary>
    public void CancelSidestepOffset()
    {
        if (_sidestepMotionHandle.IsActive())
        {
            _sidestepMotionHandle.Cancel();
        }
        if (_hasCachedSidestepRestPos && _cachedSidestepModelTransform != null)
        {
            _cachedSidestepModelTransform.localPosition = _sidestepRestLocalPos;
        }
    }

    /// <summary>
    /// 동기 논리 스텝 시뮬레이션으로 이미 확정된 강제 이동 경로를 따라 3D 시각 위치만 보간 연출합니다.
    /// 논리 타일 점유(SetCurrentTile), 함정 발동, 이벤트 발행은 절대 재수행하지 않습니다.
    /// </summary>
    public void PlayForcedMoveVisual(List<Tile> confirmedPath, float speedMultiplier = 2.5f, Action onComplete = null)
    {
        if (activeMoveCoroutine != null && this.character != null)
        {
            this.character.StopCoroutine(activeMoveCoroutine);
            activeMoveCoroutine = null;
        }
        IsForcedMoveVisualActive = false;
        _activeForcedMoveVisuals.Remove(this);
        CancelSidestepOffset();
        ReleaseCameraFollowIfOwned();
        FlushPendingForcedMoveCallback();

        if (this.character == null || confirmedPath == null || confirmedPath.Count == 0)
        {
            onComplete?.Invoke();
            return;
        }

        Tile finalTile = confirmedPath[confirmedPath.Count - 1];
        if (!Application.isPlaying || !this.character.gameObject.activeInHierarchy)
        {
            if (!Application.isPlaying && _holdForcedMoveVisualInEditMode && this.character.gameObject.activeInHierarchy)
            {
                IsForcedMoveVisualActive = true;
                _activeForcedMoveVisuals.Add(this);
                _pendingForcedMoveCompleteCallback = onComplete;
                return;
            }

            if (finalTile != null)
            {
                Vector3 destPos = finalTile.transform.position;
                this.character.transform.position = new Vector3(destPos.x, this.character.transform.position.y, destPos.z);
            }
            onComplete?.Invoke();
            return;
        }

        IsForcedMoveVisualActive = true;
        _activeForcedMoveVisuals.Add(this);
        _pendingForcedMoveCompleteCallback = onComplete;
        activeMoveCoroutine = this.character.StartCoroutine(ForcedMoveVisualRoutine(confirmedPath, speedMultiplier));
    }

    private IEnumerator ForcedMoveVisualRoutine(List<Tile> confirmedPath, float speedMultiplier)
    {
        float baseEffectiveSpeed = moveSpeed * Mathf.Max(0.1f, speedMultiplier);
        int currentIndex = 0;
        int lastDustStepIndex = -1;

        while (currentIndex < confirmedPath.Count)
        {
            if (this.character == null)
            {
                break;
            }

            Tile stepTile = confirmedPath[currentIndex];
            if (stepTile == null)
            {
                currentIndex++;
                continue;
            }

            if (currentIndex != lastDustStepIndex)
            {
                lastDustStepIndex = currentIndex;
                Vector3 dir = stepTile.transform.position - this.character.transform.position;
                EmitMoveDustVfx(CombatVFXPresetRegistry.DashDustId, dir);
            }

            float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
            float effectiveSpeed = baseEffectiveSpeed * battleSpeed;

            Vector3 rawTargetPos = stepTile.transform.position;
            Vector3 targetPos = new Vector3(rawTargetPos.x, this.character.transform.position.y, rawTargetPos.z);
            this.character.transform.position = Vector3.MoveTowards(this.character.transform.position, targetPos, effectiveSpeed * Time.deltaTime);

            if (Vector3.Distance(this.character.transform.position, targetPos) < 0.05f)
            {
                this.character.transform.position = targetPos;
                currentIndex++;
            }

            yield return null;
        }

        if (this.character != null && confirmedPath.Count > 0)
        {
            Tile finalTile = confirmedPath[confirmedPath.Count - 1];
            if (finalTile != null)
            {
                Vector3 destPos = finalTile.transform.position;
                this.character.transform.position = new Vector3(destPos.x, this.character.transform.position.y, destPos.z);
            }
        }

        activeMoveCoroutine = null;
        IsForcedMoveVisualActive = false;
        _activeForcedMoveVisuals.Remove(this);
        FlushPendingForcedMoveCallback();
    }

    /// <summary>
    /// 이동 플래그와 속도 배율에 따라 일반 이동 먼지(StepDust)와 돌진·강제 이동 먼지(DashDust)를 구분합니다.
    /// 순간이동(Teleport)은 이동 먼지를 생성하지 않습니다.
    /// </summary>
    public static int ResolveMoveDustPreset(MoveFlag moveFlags, float speedMultiplier)
    {
        if (moveFlags.HasFlag(MoveFlag.Teleport))
        {
            return CombatVFXPresetRegistry.NoneId;
        }

        if (moveFlags.HasFlag(MoveFlag.Forced) || moveFlags.HasFlag(MoveFlag.Dash) || speedMultiplier >= 1.5f)
        {
            return CombatVFXPresetRegistry.DashDustId;
        }

        return CombatVFXPresetRegistry.StepDustId;
    }

    private void EmitMoveDustVfx(int presetId, Vector3 travelDirection)
    {
        if (presetId == CombatVFXPresetRegistry.NoneId || this.character == null || CombatVFXServiceLocator.Current == null)
        {
            return;
        }

        travelDirection.y = 0f;
        Quaternion rot = travelDirection.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(travelDirection.normalized)
            : this.character.transform.rotation;

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        CombatVFXRequest req = CombatVFXRequest.Create(
            presetId,
            this.character.transform.position + Vector3.up * 0.06f,
            rot,
            scale: presetId == CombatVFXPresetRegistry.DashDustId ? 1.05f : 0.85f,
            speedScale: battleSpeed);
        CombatVFXServiceLocator.Play(in req);
    }

    /// <summary>
    /// 비전투 탐색 이동의 String Pulling 시각 보간 세그먼트 정보입니다.
    /// 논리 타일 인덱스 범위([firstPathIndex..lastPathIndex])를 유지해 스텝 정산 불변식을 보존합니다.
    /// </summary>
    public readonly struct ExploreVisualSegment
    {
        public readonly Vector3 startPosXZ;
        public readonly Vector3 endPosXZ;
        public readonly int firstPathIndex;
        public readonly int lastPathIndex;

        public ExploreVisualSegment(Vector3 startPosXZ, Vector3 endPosXZ, int firstPathIndex, int lastPathIndex)
        {
            this.startPosXZ = startPosXZ;
            this.endPosXZ = endPosXZ;
            this.firstPathIndex = firstPathIndex;
            this.lastPathIndex = lastPathIndex;
        }
    }

    private readonly List<ExploreVisualSegment> _exploreSegmentsBuffer = new List<ExploreVisualSegment>(8);

    /// <summary>
    /// 시야가 트인 직선 구간에 한해 탐색 이동 경로를 String Pulling으로 직선화한 시각 보간 세그먼트를 생성합니다.
    /// 논리 타일 경로(movePath)는 변형하지 않으며 각 세그먼트가 대응하는 논리 인덱스 범위를 보존합니다.
    /// </summary>
    public static void BuildExploreVisualSegments(
        Vector3 startWorldPos,
        IReadOnlyList<Tile> movePath,
        GameMap gameMap,
        CharacterMove mover,
        List<ExploreVisualSegment> results)
    {
        if (results == null)
        {
            return;
        }

        results.Clear();
        if (movePath == null || movePath.Count == 0)
        {
            return;
        }

        Vector3 anchorPosXZ = new Vector3(startWorldPos.x, 0f, startWorldPos.z);
        int anchorIndex = 0;

        while (anchorIndex < movePath.Count)
        {
            Tile anchorTile = movePath[anchorIndex];
            if (anchorTile == null)
            {
                anchorIndex++;
                continue;
            }

            int selectedLastIndex = anchorIndex;
            Vector3 selectedEndPosXZ = new Vector3(anchorTile.transform.position.x, 0f, anchorTile.transform.position.z);

            if (gameMap != null && anchorIndex < movePath.Count - 1)
            {
                for (int candidateIdx = movePath.Count - 1; candidateIdx > anchorIndex; candidateIdx--)
                {
                    Tile candidateTile = movePath[candidateIdx];
                    if (candidateTile == null)
                    {
                        continue;
                    }

                    Vector3 candidateEndXZ = new Vector3(candidateTile.transform.position.x, 0f, candidateTile.transform.position.z);
                    if (CanStringPullExploreSegment(anchorPosXZ, candidateEndXZ, movePath, anchorIndex, candidateIdx, gameMap, mover))
                    {
                        selectedLastIndex = candidateIdx;
                        selectedEndPosXZ = candidateEndXZ;
                        break;
                    }
                }
            }

            results.Add(new ExploreVisualSegment(anchorPosXZ, selectedEndPosXZ, anchorIndex, selectedLastIndex));
            anchorPosXZ = selectedEndPosXZ;
            anchorIndex = selectedLastIndex + 1;
        }
    }

    private static bool CanStringPullExploreSegment(
        Vector3 startXZ,
        Vector3 endXZ,
        IReadOnlyList<Tile> movePath,
        int firstPathIndex,
        int lastPathIndex,
        GameMap gameMap,
        CharacterMove mover)
    {
        // 중간 경로 타일 중 하나라도 통과 불가/null이면 직선 단축 금지
        for (int i = firstPathIndex; i <= lastPathIndex; i++)
        {
            Tile pathTile = movePath[i];
            if (pathTile == null || !IsExploreTilePassable(pathTile, mover))
            {
                return false;
            }
        }

        Vector3 delta = endXZ - startXZ;
        delta.y = 0f;
        float dist = delta.magnitude;
        if (dist <= 0.001f)
        {
            return true;
        }

        Vector3 dir = delta / dist;
        Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
        float cellSize = gameMap.CellSize > 0.01f ? gameMap.CellSize : 1f;
        float sampleStep = Mathf.Max(0.1f, cellSize * 0.25f);
        float clearance = Mathf.Max(0.05f, cellSize * 0.22f);
        int sampleCount = Mathf.Max(1, Mathf.CeilToInt(dist / sampleStep));

        for (int i = 1; i <= sampleCount; i++)
        {
            float t = (float)i / sampleCount;
            Vector3 center = Vector3.Lerp(startXZ, endXZ, t);

            if (!IsExploreSamplePassable(center, gameMap, mover))
            {
                return false;
            }

            // 캐릭터 몸체가 벽/장애물 모서리를 스치거나 관통하지 않도록 좌우 여유 폭도 함께 검사
            if (!IsExploreSamplePassable(center + perp * clearance, gameMap, mover) ||
                !IsExploreSamplePassable(center - perp * clearance, gameMap, mover))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsExploreSamplePassable(Vector3 samplePos, GameMap gameMap, CharacterMove mover)
    {
        Tile tile = gameMap.GetTileAtWorldPosition(samplePos);
        return IsExploreTilePassable(tile, mover);
    }

    private static bool IsExploreTilePassable(Tile tile, CharacterMove mover)
    {
        if (tile == null || tile.isBlocked)
        {
            return false;
        }

        if (tile.occupyingDestructible != null && !tile.occupyingDestructible.isDead)
        {
            return false;
        }

        if (mover != null)
        {
            return tile.CanEnter(mover);
        }

        return tile.isWalkable && (tile.occupyingCharacter == null || tile.occupyingCharacter.isDead);
    }

    /// <summary>
    /// 비전투 탐색 이동 전용 진입점입니다.
    /// 논리 타일 스텝·인접 상호작용 불변식은 그대로 유지하며 시야가 트인 직선 구간만 시각 보간(String Pulling)합니다.
    /// </summary>
    public void MoveAlongExplorePath(List<Tile> movePath, Tile destinationTile, Action onComplete = null)
    {
        MoveAlongPathInternal(movePath, destinationTile, onComplete, MoveFlag.Normal, 1.0f, null, false, false, smoothVisualPath: true);
    }

    public void MoveAlongPath(List<Tile> movePath, Tile destinationTile, Action onComplete = null, MoveFlag moveFlags = MoveFlag.Normal, float speedMultiplier = 1.0f, Action onHalfway = null, bool trackCamera = false, bool consumeMoveStamina = false)
    {
        MoveAlongPathInternal(movePath, destinationTile, onComplete, moveFlags, speedMultiplier, onHalfway, trackCamera, consumeMoveStamina, smoothVisualPath: false);
    }

    private void MoveAlongPathInternal(List<Tile> movePath, Tile destinationTile, Action onComplete, MoveFlag moveFlags, float speedMultiplier, Action onHalfway, bool trackCamera, bool consumeMoveStamina, bool smoothVisualPath)
    {
        if (activeMoveCoroutine != null && this.character != null)
        {
            this.character.StopCoroutine(activeMoveCoroutine);
            activeMoveCoroutine = null;
        }
        IsForcedMoveVisualActive = false;
        _activeForcedMoveVisuals.Remove(this);
        ReleaseCameraFollowIfOwned();
        FlushPendingForcedMoveCallback();

        Vector2Int fromCoord = currentTile != null ? currentTile.GetCoord() : Vector2Int.zero;
        Vector2Int toCoord = destinationTile != null ? destinationTile.GetCoord() : fromCoord;

        if (movePath == null || movePath.Count == 0 || (movePath.Count == 1 && movePath[0] == currentTile))
        {
            bool isForced = moveFlags.HasFlag(MoveFlag.Forced);
            bool isTeleport = moveFlags.HasFlag(MoveFlag.Teleport);
            if (isForced && this.character != null)
            {
                MoveInfo zeroInfo = new MoveInfo(this.character, fromCoord, toCoord, moveFlags);
                zeroInfo.moveMultiplier = speedMultiplier;
                CombatEventDispatcher.DispatchBeforeForcedMove(this.character.eventBus, ref zeroInfo);
                CombatEventDispatcher.DispatchAfterForcedMove(this.character.eventBus, zeroInfo);
            }

            bool blockedByCC = !isForced && this.character != null &&
                               (this.character.IsIncapacitated() || (!isTeleport && (this.character.IsRooted() || this.character.IsAnchored())));
            if (this.character != null && !this.character.isDead && !blockedByCC)
            {
                onHalfway?.Invoke();
            }
            onComplete?.Invoke();
            return;
        }

        activeMoveCoroutine = this.character.StartCoroutine(StartMoveCoroutineInternal(movePath, destinationTile, onComplete, moveFlags, speedMultiplier, onHalfway, trackCamera, consumeMoveStamina, smoothVisualPath));
    }

    /// <summary>
    /// 이미 인접한 목표 타일을 향해 반 칸 전진 돌격했다가 원래 위치로 복귀하며,
    /// 전진 정점(50% 지점)에서 onHalfway 콜백을 실행합니다.
    /// </summary>
    public void LungeTowardsTile(Tile targetTile, Action onHalfway = null, Action onComplete = null, float speedMultiplier = 2.5f)
    {
        if (this.character == null || this.character.isDead || this.character.IsIncapacitated() || this.character.IsRooted() || targetTile == null)
        {
            onComplete?.Invoke();
            return;
        }

        if (activeMoveCoroutine != null)
        {
            this.character.StopCoroutine(activeMoveCoroutine);
            activeMoveCoroutine = null;
        }

        activeMoveCoroutine = this.character.StartCoroutine(LungeRoutine(targetTile, onHalfway, onComplete, speedMultiplier));
    }

    private IEnumerator LungeRoutine(Tile targetTile, Action onHalfway, Action onComplete, float speedMultiplier)
    {
        if (this.character == null || this.character.isDead || this.character.IsIncapacitated() || this.character.IsRooted() || targetTile == null)
        {
            activeMoveCoroutine = null;
            onComplete?.Invoke();
            yield break;
        }

        this.character.currentState = CharacterState.Move;
        LookAtTile(targetTile);

        Vector3 startPos = currentTile != null
            ? new Vector3(currentTile.transform.position.x, this.character.transform.position.y, currentTile.transform.position.z)
            : this.character.transform.position;
        Vector3 targetPosXZ = new Vector3(targetTile.transform.position.x, startPos.y, targetTile.transform.position.z);
        Vector3 midPoint = Vector3.Lerp(startPos, targetPosXZ, 0.5f);
        float baseEffectiveSpeed = moveSpeed * Mathf.Max(0.1f, speedMultiplier);
        EmitMoveDustVfx(CombatVFXPresetRegistry.DashDustId, targetPosXZ - startPos);

        while (Vector3.Distance(this.character.transform.position, midPoint) > 0.02f)
        {
            if (this.character == null || this.character.isDead || this.character.IsIncapacitated() || this.character.IsRooted())
            {
                if (this.character != null && !this.character.isDead)
                {
                    this.character.transform.position = startPos;
                    if (this.character.currentState == CharacterState.Move)
                    {
                        this.character.currentState = CharacterState.Idle;
                    }
                }
                activeMoveCoroutine = null;
                onComplete?.Invoke();
                yield break;
            }

            float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
            float effectiveSpeed = baseEffectiveSpeed * battleSpeed;
            this.character.transform.position = Vector3.MoveTowards(this.character.transform.position, midPoint, effectiveSpeed * Time.deltaTime);
            yield return null;
        }

        if (this.character == null || this.character.isDead || this.character.IsIncapacitated() || this.character.IsRooted())
        {
            if (this.character != null && !this.character.isDead)
            {
                this.character.transform.position = startPos;
                if (this.character.currentState == CharacterState.Move)
                {
                    this.character.currentState = CharacterState.Idle;
                }
            }
            activeMoveCoroutine = null;
            onComplete?.Invoke();
            yield break;
        }

        this.character.transform.position = midPoint;
        onHalfway?.Invoke();

        while (this.character != null && !this.character.isDead && Vector3.Distance(this.character.transform.position, startPos) > 0.02f)
        {
            float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
            float effectiveSpeed = baseEffectiveSpeed * battleSpeed;
            this.character.transform.position = Vector3.MoveTowards(this.character.transform.position, startPos, effectiveSpeed * Time.deltaTime);
            yield return null;
        }

        if (this.character != null && !this.character.isDead)
        {
            this.character.transform.position = startPos;
            SetFacingDirection(_facingDirection, true);
            if (this.character.currentState != CharacterState.Die)
            {
                this.character.currentState = CharacterState.Idle;
            }
        }

        activeMoveCoroutine = null;
        onComplete?.Invoke();
    }

    private IEnumerator StartMoveCoroutine(List<Tile> movePath, Tile destinationTile, Action onComplete = null, MoveFlag moveFlags = MoveFlag.Normal, float speedMultiplier = 1.0f, Action onHalfway = null, bool trackCamera = false, bool consumeMoveStamina = false)
    {
        return StartMoveCoroutineInternal(movePath, destinationTile, onComplete, moveFlags, speedMultiplier, onHalfway, trackCamera, consumeMoveStamina, smoothVisualPath: false);
    }

    private IEnumerator StartMoveCoroutineInternal(List<Tile> movePath, Tile destinationTile, Action onComplete = null, MoveFlag moveFlags = MoveFlag.Normal, float speedMultiplier = 1.0f, Action onHalfway = null, bool trackCamera = false, bool consumeMoveStamina = false, bool smoothVisualPath = false)
    {
        // 1. 이동 직전 이벤트 (IOnBeforeMove / IOnBeforeForcedMove)
        Vector2Int fromCoord = currentTile != null ? currentTile.GetCoord() : Vector2Int.zero;
        Vector2Int toCoord = destinationTile != null ? destinationTile.GetCoord() : fromCoord;
        bool isForced = moveFlags.HasFlag(MoveFlag.Forced);
        bool isTeleport = moveFlags.HasFlag(MoveFlag.Teleport);

        MoveInfo beforeInfo = new MoveInfo(this.character, fromCoord, toCoord, moveFlags);
        beforeInfo.moveMultiplier = speedMultiplier;

        if (this.character != null)
        {
            CombatResolutionBarrier.BeginScope();
            try
            {
                if (isForced)
                {
                    CombatEventDispatcher.DispatchBeforeForcedMove(this.character.eventBus, ref beforeInfo);
                }
                else
                {
                    CombatEventDispatcher.DispatchBeforeMove(this.character.eventBus, ref beforeInfo);
                }
            }
            finally
            {
                CombatResolutionBarrier.EndScope();
            }
        }

        bool blockedByCC = !isForced && this.character != null &&
                           (this.character.IsIncapacitated() || (!isTeleport && this.character.IsRooted()));

        if (beforeInfo.isCanceled || this.character == null || this.character.isDead || blockedByCC)
        {
            if (moveFlags.HasFlag(MoveFlag.Dash) && this.character != null && movePath != null && movePath.Count > 0)
            {
                this.character.dashMoveStack = Mathf.Max(0, this.character.dashMoveStack - movePath.Count);
            }
            if (this.character != null && this.character.currentState != CharacterState.Die)
            {
                this.character.currentState = CharacterState.Idle;
            }
            activeMoveCoroutine = null;
            // 이동 취소·사망·CC(Stun/Root) 차단 시 onHalfway 타격 콜백을 실행하지 않음
            onComplete?.Invoke();
            yield break;
        }

        // 순간이동(MoveFlag.Teleport): 중간 타일 및 출혈 이동 피해 면제, 도착 타일 함정·장판만 발동
        if (isTeleport)
        {
            if (destinationTile != null)
            {
                Vector3 destPos = destinationTile.transform.position;
                this.character.transform.position = new Vector3(destPos.x, this.character.transform.position.y, destPos.z);
                SetCurrentTile(destinationTile, triggerTileHazards: true, moveFlags: moveFlags);
            }

            onHalfway?.Invoke();

            if (this.character != null && !this.character.isDead)
            {
                if (this.character.currentState != CharacterState.Die)
                {
                    this.character.currentState = CharacterState.Idle;
                }
                Vector2Int teleportFinalCoord = currentTile != null ? currentTile.GetCoord() : toCoord;
                MoveInfo teleportAfterInfo = new MoveInfo(this.character, fromCoord, teleportFinalCoord, moveFlags);
                teleportAfterInfo.moveMultiplier = speedMultiplier;
                CombatResolutionBarrier.BeginScope();
                try
                {
                    CombatEventDispatcher.DispatchAfterMove(this.character.eventBus, teleportAfterInfo);
                }
                finally
                {
                    CombatResolutionBarrier.EndScope();
                }
            }

            activeMoveCoroutine = null;
            onComplete?.Invoke();
            yield break;
        }

        if (trackCamera && this.character != null && !isForced)
        {
            _isTrackingCameraFollow = true;
            RequestCameraFollowStart();
        }

        if (this.character != null && this.character.currentState != CharacterState.Die)
        {
            this.character.currentState = CharacterState.Move;
        }

        Vector3 startPosXZ = this.character != null
            ? new Vector3(this.character.transform.position.x, 0f, this.character.transform.position.z)
            : Vector3.zero;
        Vector3 finalPosXZ = destinationTile != null
            ? new Vector3(destinationTile.transform.position.x, 0f, destinationTile.transform.position.z)
            : startPosXZ;
        float totalDistanceXZ = Vector3.Distance(startPosXZ, finalPosXZ);
        bool halfwayInvoked = false;

        float baseEffectiveSpeed = moveSpeed * Mathf.Max(0.1f, speedMultiplier);
        int currentIndex = 0;
        int lastSidestepTriggeredIndex = -1;
        int lastDustStepIndex = -1;
        int lastStaminaCheckedIndex = -1;
        int moveDustPresetId = ResolveMoveDustPreset(moveFlags, speedMultiplier);
        bool interruptedMidPath = false;

        // 비전투 탐색 이동 한정 String Pulling 시각 보간: 3D 이동 궤적만 직선화하고 논리 스텝은 movePath 순서대로 전부 정산
        bool useExploreSmoothing = smoothVisualPath && !isForced && !isTeleport && !consumeMoveStamina && this.character != null;
        if (useExploreSmoothing)
        {
            GameMap exploreMap = (currentTile != null && currentTile.ownerMap != null)
                ? currentTile.ownerMap
                : (destinationTile != null && destinationTile.ownerMap != null ? destinationTile.ownerMap : GameMap.current);
            BuildExploreVisualSegments(this.character.transform.position, movePath, exploreMap, this, _exploreSegmentsBuffer);

            int nextLogicalIndex = 0;
            for (int segIdx = 0; segIdx < _exploreSegmentsBuffer.Count && !interruptedMidPath && this.character != null; segIdx++)
            {
                ExploreVisualSegment seg = _exploreSegmentsBuffer[segIdx];
                Vector3 segDelta = seg.endPosXZ - seg.startPosXZ;
                segDelta.y = 0f;
                float segLenSq = segDelta.sqrMagnitude;
                float prevThreshold = 0f;
                nextLogicalIndex = Mathf.Max(nextLogicalIndex, seg.firstPathIndex);

                while (this.character != null)
                {
                    if (this.character.isDead || this.character.IsIncapacitated() || this.character.IsRooted() || this.character.IsAnchored())
                    {
                        interruptedMidPath = true;
                        break;
                    }

                    float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
                    float effectiveSpeed = baseEffectiveSpeed * battleSpeed;
                    float effectiveTurnSpeed = turnSpeed * battleSpeed;

                    Vector3 targetPos = new Vector3(seg.endPosXZ.x, this.character.transform.position.y, seg.endPosXZ.z);
                    this.character.transform.position = Vector3.MoveTowards(this.character.transform.position, targetPos, effectiveSpeed * Time.deltaTime);

                    Vector3 directionVector = targetPos - this.character.transform.position;
                    directionVector.y = 0f;
                    if (directionVector.sqrMagnitude > 0.0001f)
                    {
                        LookDirection newDirection = GetDirectionFromVector(directionVector);
                        SetFacingDirection(newDirection, false);

                        Quaternion targetRotation = Quaternion.LookRotation(directionVector);
                        this.character.transform.rotation = Quaternion.RotateTowards(this.character.transform.rotation, targetRotation, effectiveTurnSpeed * Time.deltaTime);
                    }

                    Vector3 curPosXZ = new Vector3(this.character.transform.position.x, 0f, this.character.transform.position.z);
                    bool reachedSegmentEnd = Vector3.Distance(this.character.transform.position, targetPos) < 0.05f;
                    if (reachedSegmentEnd)
                    {
                        this.character.transform.position = targetPos;
                        curPosXZ = seg.endPosXZ;
                    }

                    float segProgress = reachedSegmentEnd || segLenSq <= 0.0001f
                        ? 1f
                        : Mathf.Clamp01(Vector3.Dot(curPosXZ - seg.startPosXZ, segDelta) / segLenSq);

                    while (nextLogicalIndex <= seg.lastPathIndex)
                    {
                        Tile stepTile = movePath[nextLogicalIndex];
                        if (stepTile == null)
                        {
                            nextLogicalIndex++;
                            continue;
                        }

                        float stepThreshold;
                        if (nextLogicalIndex == seg.lastPathIndex || segLenSq <= 0.0001f)
                        {
                            stepThreshold = 1f;
                        }
                        else
                        {
                            Vector3 stepPosXZ = new Vector3(stepTile.transform.position.x, 0f, stepTile.transform.position.z);
                            stepThreshold = Mathf.Clamp01(Vector3.Dot(stepPosXZ - seg.startPosXZ, segDelta) / segLenSq);
                            if (stepThreshold < prevThreshold)
                            {
                                stepThreshold = prevThreshold;
                            }
                            prevThreshold = stepThreshold;
                        }

                        if (!reachedSegmentEnd && segProgress < stepThreshold)
                        {
                            break;
                        }

                        if (nextLogicalIndex != lastDustStepIndex && moveDustPresetId != CombatVFXPresetRegistry.NoneId)
                        {
                            lastDustStepIndex = nextLogicalIndex;
                            EmitMoveDustVfx(moveDustPresetId, segDelta);
                        }

                        if (nextLogicalIndex != lastSidestepTriggeredIndex &&
                            stepTile.occupyingCharacter != null &&
                            stepTile.occupyingCharacter != this.character &&
                            !stepTile.occupyingCharacter.isDead &&
                            this.character.IsFriendlyTo(stepTile.occupyingCharacter) &&
                            stepTile.occupyingCharacter.characterMove != null)
                        {
                            lastSidestepTriggeredIndex = nextLogicalIndex;
                            stepTile.occupyingCharacter.characterMove.PlaySidestepOffset(segDelta);
                        }

                        bool canContinue = StepToTile(stepTile, moveFlags, triggerTileHazards: true, consumeMoveStamina: false);
                        nextLogicalIndex++;
                        currentIndex = nextLogicalIndex;

                        if (!canContinue)
                        {
                            interruptedMidPath = true;
                            break;
                        }
                    }

                    if (interruptedMidPath || reachedSegmentEnd)
                    {
                        break;
                    }

                    yield return null;
                }
            }
        }
        else while (currentIndex < movePath.Count)
        {
            if (this.character == null || this.character.isDead ||
                (!isForced && (this.character.IsIncapacitated() || this.character.IsRooted() || this.character.IsAnchored() ||
                 (consumeMoveStamina && this.character.isJuggernautActive))))
            {
                interruptedMidPath = true;
                break;
            }

            Tile stepTile = movePath[currentIndex];
            if (stepTile == null)
            {
                currentIndex++;
                continue;
            }

            if (consumeMoveStamina && !isForced && currentIndex != lastStaminaCheckedIndex)
            {
                lastStaminaCheckedIndex = currentIndex;
                if (stepTile != currentTile && !this.character.CanAffordMoveSteps(1))
                {
                    RestoreToLastUnoccupiedSafeTileIfPassingThroughAlly();
                    interruptedMidPath = true;
                    break;
                }
            }

            if (currentIndex != lastDustStepIndex && moveDustPresetId != CombatVFXPresetRegistry.NoneId)
            {
                lastDustStepIndex = currentIndex;
                Vector3 dustDir = stepTile.transform.position - this.character.transform.position;
                EmitMoveDustVfx(moveDustPresetId, dustDir);
            }

            // 아군 점유 타일 경유 통과 시 서 있던 아군 모델 비켜서기 오프셋 연출 1회 트리거
            if (currentIndex != lastSidestepTriggeredIndex &&
                stepTile.occupyingCharacter != null &&
                stepTile.occupyingCharacter != this.character &&
                !stepTile.occupyingCharacter.isDead &&
                this.character.IsFriendlyTo(stepTile.occupyingCharacter) &&
                stepTile.occupyingCharacter.characterMove != null)
            {
                lastSidestepTriggeredIndex = currentIndex;
                Vector3 travelDir = stepTile.transform.position - this.character.transform.position;
                stepTile.occupyingCharacter.characterMove.PlaySidestepOffset(travelDir);
            }

            float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
            float effectiveSpeed = baseEffectiveSpeed * battleSpeed;
            float effectiveTurnSpeed = turnSpeed * battleSpeed;

            // 목표 위치(캐릭터 지상 Y 평면 유지)로 이동 및 일반 이동 시 수평 회전 보간
            Vector3 rawTargetPos = stepTile.transform.position;
            Vector3 targetPos = new Vector3(rawTargetPos.x, this.character.transform.position.y, rawTargetPos.z);
            this.character.transform.position = Vector3.MoveTowards(this.character.transform.position, targetPos, effectiveSpeed * Time.deltaTime);

            Vector3 directionVector = targetPos - this.character.transform.position;
            directionVector.y = 0f;
            if (directionVector.sqrMagnitude > 0.0001f && !isForced && !isTeleport)
            {
                // 이동 시작 시 논리적 바라보는 방향 업데이트 (실제 3D 회전은 아래에서 보간 처리되므로 updateRotation = false)
                LookDirection newDirection = GetDirectionFromVector(directionVector);
                SetFacingDirection(newDirection, false);

                Quaternion targetRotation = Quaternion.LookRotation(directionVector);
                this.character.transform.rotation = Quaternion.RotateTowards(this.character.transform.rotation, targetRotation, effectiveTurnSpeed * Time.deltaTime);
            }

            if (!halfwayInvoked && onHalfway != null)
            {
                Vector3 currentPosXZ = new Vector3(this.character.transform.position.x, 0f, this.character.transform.position.z);
                float remainingXZ = Vector3.Distance(currentPosXZ, finalPosXZ);
                if (totalDistanceXZ <= 0.01f || remainingXZ <= totalDistanceXZ * 0.5f)
                {
                    halfwayInvoked = true;
                    onHalfway.Invoke();

                    if (this.character == null || this.character.isDead)
                    {
                        interruptedMidPath = true;
                        break;
                    }
                }
            }

            // 도착 판정 및 좌표 스냅
            if (Vector3.Distance(this.character.transform.position, targetPos) < 0.1f)
            {
                this.character.transform.position = targetPos;
                // 중간 타일 1칸 스텝 정산: 출혈(기존 보유분) → 함정 → 장판(FIFO) → 실제 이동 칸 스태미나 차감 → 사망/Stun/Root 중단
                bool canContinue = StepToTile(stepTile, moveFlags, triggerTileHazards: true, consumeMoveStamina: consumeMoveStamina);
                currentIndex++;

                if (!canContinue)
                {
                    interruptedMidPath = true;
                    break;
                }
            }

            yield return null;
        }

        if (interruptedMidPath)
        {
            if (moveFlags.HasFlag(MoveFlag.Dash) && this.character != null && movePath != null)
            {
                int unmoved = movePath.Count - currentIndex;
                if (unmoved > 0)
                {
                    this.character.dashMoveStack = Mathf.Max(0, this.character.dashMoveStack - unmoved);
                }
            }
            activeMoveCoroutine = null;
            ReleaseCameraFollowIfOwned();
            if (this.character != null && !this.character.isDead)
            {
                if (this.character.currentState == CharacterState.Move)
                {
                    this.character.currentState = CharacterState.Idle;
                }
                SetFacingDirection(_facingDirection, true);

                Vector2Int stopCoord = currentTile != null ? currentTile.GetCoord() : fromCoord;
                MoveInfo stopAfterInfo = new MoveInfo(this.character, fromCoord, stopCoord, moveFlags);
                stopAfterInfo.moveMultiplier = speedMultiplier;
                CombatResolutionBarrier.BeginScope();
                try
                {
                    if (isForced)
                    {
                        CombatEventDispatcher.DispatchAfterForcedMove(this.character.eventBus, stopAfterInfo);
                    }
                    else
                    {
                        CombatEventDispatcher.DispatchAfterMove(this.character.eventBus, stopAfterInfo);
                    }
                }
                finally
                {
                    CombatResolutionBarrier.EndScope();
                }
            }
            onComplete?.Invoke();
            yield break;
        }

        // 이동 완료 후 최종 타일 및 수직 정렬/회전 스냅 보장 (마지막 스텝과 동일 타일이면 중복 발동하지 않음)
        if (!halfwayInvoked && onHalfway != null)
        {
            halfwayInvoked = true;
            onHalfway.Invoke();
        }

        if (this.character == null || this.character.isDead)
        {
            activeMoveCoroutine = null;
            ReleaseCameraFollowIfOwned();
            onComplete?.Invoke();
            yield break;
        }

        if (destinationTile != null)
        {
            Vector3 destPos = destinationTile.transform.position;
            this.character.transform.position = new Vector3(destPos.x, this.character.transform.position.y, destPos.z);
        }
        SetFacingDirection(_facingDirection, true);

        StepToTile(destinationTile, moveFlags, triggerTileHazards: true, consumeMoveStamina: consumeMoveStamina);

        if (this.character == null || this.character.isDead)
        {
            activeMoveCoroutine = null;
            ReleaseCameraFollowIfOwned();
            onComplete?.Invoke();
            yield break;
        }

        if (this.character != null && this.character.currentState != CharacterState.Die)
        {
            this.character.currentState = CharacterState.Idle;
        }

        // 2. 이동 직후 이벤트 (IOnAfterMove / IOnAfterForcedMove)
        Vector2Int currentCoord = currentTile != null ? currentTile.GetCoord() : toCoord;
        MoveInfo afterInfo = new MoveInfo(this.character, fromCoord, currentCoord, moveFlags);
        afterInfo.moveMultiplier = speedMultiplier;

        if (this.character != null)
        {
            CombatResolutionBarrier.BeginScope();
            try
            {
                if (moveFlags.HasFlag(MoveFlag.Forced))
                {
                    CombatEventDispatcher.DispatchAfterForcedMove(this.character.eventBus, afterInfo);
                }
                else
                {
                    CombatEventDispatcher.DispatchAfterMove(this.character.eventBus, afterInfo);
                }
            }
            finally
            {
                CombatResolutionBarrier.EndScope();
            }
        }

        activeMoveCoroutine = null;
        ReleaseCameraFollowIfOwned();

        // 콜백 호출
        onComplete?.Invoke();
    }
}
