using EventStructs;
using LitMotion;
using System;
using UnityEngine;

/// <summary>
/// 바위, 상자, 폭탄 배럴, 고대 석판 등 피격을 받아 파괴될 수 있는 경량 맵 오브젝트 컴포넌트.
/// 스스로 턴을 소모하지 않으며, 승패 판정에 영향을 주지 않는 중립(Neutral) 엔티티로 동작합니다.
/// </summary>
public class DestructibleObject : MonoBehaviour, IDamageable
{
    private static readonly int BaseColorShaderId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorShaderId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorShaderId = Shader.PropertyToID("_EmissionColor");

    private static readonly Color HitFlashTint = new Color(1.00f, 0.78f, 0.58f, 1f);
    private static readonly Color HitFlashEmission = new Color(0.55f, 0.34f, 0.16f, 1f);
    private static readonly Color HitReducedTint = new Color(0.86f, 0.72f, 0.60f, 1f);
    private static readonly Color DestroyDebrisColor = new Color(0.84f, 0.72f, 0.54f, 1f);
    private static readonly Color DestroyTileFlashColor = new Color(0.95f, 0.68f, 0.38f, 1f);
    private static readonly Color NeutralTint = Color.white;
    private static readonly Color NeutralEmission = Color.black;

    private const float BaseHitFlashDuration = 0.20f;

    [Header("Basic Info")]
    public string objectName = "DestructibleObject";
    [SerializeField]
    private float _maxHealth = 30f;
    public float maxHealth => _maxHealth;

    [SerializeField]
    private float _curHealth;
    public float curHealth => _curHealth;

    public bool isDead => _curHealth <= 0f;

    [Header("Faction")]
    public CharacterFaction faction = CharacterFaction.Neutral;
    CharacterFaction IDamageable.faction => faction;

    /// <summary>오브젝트가 완전히 파괴되었을 때 발행되는 이벤트 (StageManager 등이 구독하여 타일 복구/보상 드롭 처리)</summary>
    public event Action<DestructibleObject> OnDestroyed;

    /// <summary>오브젝트의 피격 시 체력 변경 이벤트</summary>
    public event Action<DestructibleObject, float> OnHealthChanged;

    /// <summary>UI 계층(DamageIndicatorManager)이 구독하는 전역 파괴 오브젝트 피해 표시 이벤트 (L2→L4 역참조 차단)</summary>
    public static event Action<DestructibleObject, float, DamageFlag> OnAnyDamagedIndicator;

    /// <summary>L3 Managers(BattleManager 등)가 구독하는 전역 파괴 오브젝트 피격 이벤트 (카메라 셰이크 등 연출 브릿지)</summary>
    public static event Action<DestructibleObject, DamageInfo> OnAnyHit;

    /// <summary>L3 Managers(BattleManager 등)가 구독하는 전역 파괴 오브젝트 파괴 이벤트 (파괴 셰이크·히트스톱 브릿지)</summary>
    public static event Action<DestructibleObject> OnAnyDestroyed;

    private Tile _occupiedTile;
    public Tile occupiedTile => _occupiedTile;

    private Renderer[] _cachedRenderers;
    private MaterialPropertyBlock _flashPropertyBlock;
    private MotionHandle _flashMotionHandle;
    private Action<float> _onFlashUpdate;
    private Action _onFlashComplete;
    private bool _isFlashActive;
    private bool _hasAppliedFlashBlock;
    private bool _useReducedFlash;
    private float _lastBrightFlashTime = float.NegativeInfinity;
    private float _editModeClock;
    private float _flashDurationCurrent;
    private float _flashElapsedForTest;
    private Color _lastAppliedFlashTint;
    private Color _lastAppliedFlashEmission;

    /// <summary>EditMode 단위 테스트에서 플래시 스로틀(0.34s) 시간을 결정론적으로 제어하기 위한 시계 공급자입니다.</summary>
    public Func<float> ClockProviderForTest { get; set; }

    public bool IsFlashActive => _isFlashActive;
    public bool HasAppliedFlashBlock => _hasAppliedFlashBlock;
    public bool IsFlashReducedOrThrottled => _useReducedFlash;
    public Color LastAppliedFlashTint => _lastAppliedFlashTint;
    public Color LastAppliedFlashEmission => _lastAppliedFlashEmission;

    private void Awake()
    {
        if (_curHealth <= 0f && _maxHealth > 0f)
        {
            _curHealth = _maxHealth;
        }
    }

    private void OnDisable()
    {
        ResetFlashImmediate();
    }

    private void OnDestroy()
    {
        ResetFlashImmediate();
    }

    /// <summary>
    /// 이 파괴 오브젝트를 지정된 타일에 바인딩하고 지형을 Obstacle로 동기화합니다.
    /// 파괴 시 타일 점유를 해제하고 지형을 Walkable로 복구합니다.
    /// </summary>
    public void BindToTile(Tile tile)
    {
        if (_occupiedTile != null && _occupiedTile != tile && _occupiedTile.occupyingDestructible == this)
        {
            _occupiedTile.occupyingDestructible = null;
        }

        _occupiedTile = tile;
        if (_occupiedTile != null)
        {
            _occupiedTile.occupyingDestructible = this;
            if (_occupiedTile.terrainType == TerrainType.Walkable)
            {
                _occupiedTile.terrainType = TerrainType.Obstacle;
            }
        }
    }

    /// <summary>
    /// 오브젝트의 최대 체력과 현재 체력을 초기화합니다.
    /// </summary>
    public virtual void Initialize(float hp)
    {
        this._maxHealth = hp;
        this._curHealth = hp;
    }

    /// <summary>
    /// 외부 공격 카드 또는 스킬로부터 데미지를 받습니다. (IDamageable 구현)
    /// </summary>
    public virtual void TakeDamage(DamageInfo info)
    {
        if (isDead) return;
        if ((info.damageFlags & DamageFlag.Preview) != 0) return;

        float damage = info.finalDamageAmount > 0f ? info.finalDamageAmount : info.baseDamageAmount;
        if (damage <= 0f) return;

        _curHealth = Mathf.Max(0f, _curHealth - damage);

        OnHealthChanged?.Invoke(this, _curHealth);

        // 데미지 플로팅 텍스트 표시 (이벤트로 UI 계층에 위임)
        OnAnyDamagedIndicator?.Invoke(this, damage, info.damageFlags);

        if (isDead)
        {
            OnAnyHit?.Invoke(this, info);
            DestroyObject();
            return;
        }

        // 비치명 피격 주스: 단일 피크 MaterialPropertyBlock 플래시 + 타일 바운스 + VFX + SFX + 전역 셰이크 브릿지
        PlayHitFlash();

        if (_occupiedTile != null)
        {
            _occupiedTile.PlayImpactFeedback(0.85f, DestroyTileFlashColor);
        }

        if (CombatVFXServiceLocator.Current != null)
        {
            CombatVFXRequest hitReq = CombatVFXRequest.Create(
                CombatVFXPresetRegistry.HitImpactId,
                transform.position + Vector3.up * 0.65f,
                Quaternion.identity,
                HitFlashTint,
                scale: 0.95f);
            CombatVFXServiceLocator.Play(in hitReq);
        }

        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_COMBAT_COLLISION, AudioServiceLocator.DefaultSfxPitchVariance, 0.85f);
        OnAnyHit?.Invoke(this, info);
    }

    /// <summary>
    /// 오브젝트 파괴 처리 (바인딩 타일 점유 해제 및 Walkable 복구, 파괴 VFX/SFX/타일 임팩트, 이벤트 발행, 게임오브젝트 파괴)
    /// </summary>
    protected virtual void DestroyObject()
    {
        ResetFlashImmediate();

        Vector3 destroyPos = transform.position;
        Tile tile = _occupiedTile;

        // 1. 바인딩된 타일이 있으면 점유를 먼저 해제한 뒤 지형을 Walkable로 복구하여
        //    지형 변경 이벤트 구독자(BattleManager.RefreshAllEnemyIntents 등)가 최신 상태를 읽도록 보장
        if (tile != null)
        {
            _occupiedTile = null;
            if (tile.occupyingDestructible == this)
            {
                tile.occupyingDestructible = null;
            }
            if (tile.terrainType == TerrainType.Obstacle)
            {
                tile.terrainType = TerrainType.Walkable;
            }
            tile.PlayImpactFeedback(1.25f, DestroyTileFlashColor);
        }

        // 2. 파괴 VFX 및 SFX 재생 (L0 서비스 로케이터 경유)
        if (CombatVFXServiceLocator.Current != null)
        {
            CombatVFXRequest burstReq = CombatVFXRequest.Create(
                CombatVFXPresetRegistry.DeathBurstId,
                destroyPos + Vector3.up * 0.45f,
                Quaternion.identity,
                DestroyDebrisColor,
                scale: 1.15f);
            CombatVFXServiceLocator.Play(in burstReq);

            CombatVFXRequest dustReq = CombatVFXRequest.Create(
                CombatVFXPresetRegistry.AoEWaveId,
                destroyPos + Vector3.up * 0.10f,
                Quaternion.identity,
                DestroyDebrisColor,
                scale: 0.90f);
            CombatVFXServiceLocator.Play(in dustReq);
        }

        AudioServiceLocator.PlaySFXWithPitchRange(AudioCueKeys.SFX_COMBAT_COLLISION, 0.78f, 0.92f, 1.0f);
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_COMBAT_DEATH, AudioServiceLocator.DefaultSfxPitchVariance, 0.85f);

        // 3. 파괴 이벤트 발행 (StageManager 보상 드롭 + BattleManager 파괴 셰이크/히트스톱 브릿지)
        OnAnyDestroyed?.Invoke(this);
        OnDestroyed?.Invoke(this);

        // 4. 게임 오브젝트 파괴 (EditMode 안전 처리)
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            DestroyImmediate(gameObject);
            return;
        }
#endif
        Destroy(gameObject);
    }

    /// <summary>
    /// EditMode 단위 테스트에서 파괴 오브젝트 피격 플래시를 결정론적으로 진행하기 위한 헬퍼입니다.
    /// </summary>
    public void AdvanceFlashForTest(float deltaTime)
    {
        float dt = Mathf.Max(0f, deltaTime);
        _editModeClock += dt;

        if (!_isFlashActive)
        {
            return;
        }

        _flashElapsedForTest += dt;
        float t = _flashDurationCurrent > 0.0001f
            ? Mathf.Clamp01(_flashElapsedForTest / _flashDurationCurrent)
            : 1f;

        if (t >= 1f)
        {
            CompleteFlash();
        }
        else
        {
            EvaluateFlashAt(t);
        }
    }

    /// <summary>
    /// 진행 중인 피격 플래시를 즉시 중단하고 MaterialPropertyBlock을 원복합니다.
    /// </summary>
    public void ResetFlashImmediate()
    {
        CancelFlashMotion(clearPropertyBlock: true);
    }

    private float GetFlashClockNow()
    {
        if (ClockProviderForTest != null)
        {
            return ClockProviderForTest();
        }

        return Application.isPlaying ? Time.unscaledTime : _editModeClock;
    }

    private void PlayHitFlash()
    {
        EnsureRendererCache();
        if (_cachedRenderers == null || _cachedRenderers.Length == 0)
        {
            return;
        }

        if (_onFlashUpdate == null)
        {
            _onFlashUpdate = EvaluateFlashAt;
        }
        if (_onFlashComplete == null)
        {
            _onFlashComplete = CompleteFlash;
        }

        CancelFlashMotion(clearPropertyBlock: false);

        bool reduceFlashing = GameFeelAccessibilitySettings.ReduceFlashing;
        float now = GetFlashClockNow();
        bool throttled = !reduceFlashing &&
                         (now - _lastBrightFlashTime) < GameFeelAccessibilitySettings.MinFlashIntervalSeconds;
        _useReducedFlash = reduceFlashing || throttled;
        if (!_useReducedFlash)
        {
            _lastBrightFlashTime = now;
        }

        float speed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        _flashDurationCurrent = Mathf.Max(0.05f, BaseHitFlashDuration / speed);
        _flashElapsedForTest = 0f;
        _isFlashActive = true;

        EvaluateFlashAt(0f);

        if (Application.isPlaying)
        {
            _flashMotionHandle = LMotion.Create(0f, 1f, _flashDurationCurrent)
                .WithOnComplete(_onFlashComplete)
                .Bind(_onFlashUpdate);
        }
    }

    private void EvaluateFlashAt(float normalizedTime)
    {
        if (!_isFlashActive)
        {
            return;
        }

        float t = Mathf.Clamp01(normalizedTime);
        float weight = t < 0.30f ? 1f : Mathf.Clamp01(1f - ((t - 0.30f) / 0.70f));

        Color tint;
        Color emission;
        if (_useReducedFlash)
        {
            tint = Color.Lerp(NeutralTint, HitReducedTint, weight);
            emission = NeutralEmission;
        }
        else
        {
            tint = Color.Lerp(NeutralTint, HitFlashTint, weight);
            emission = Color.Lerp(NeutralEmission, HitFlashEmission, weight);
        }

        ApplyFlashColors(tint, emission);
    }

    private void ApplyFlashColors(Color tint, Color emission)
    {
        _lastAppliedFlashTint = tint;
        _lastAppliedFlashEmission = emission;

        if (_flashPropertyBlock == null)
        {
            _flashPropertyBlock = new MaterialPropertyBlock();
        }

        _flashPropertyBlock.Clear();
        _flashPropertyBlock.SetColor(BaseColorShaderId, tint);
        _flashPropertyBlock.SetColor(ColorShaderId, tint);
        _flashPropertyBlock.SetColor(EmissionColorShaderId, emission);

        if (_cachedRenderers == null)
        {
            return;
        }

        for (int i = 0; i < _cachedRenderers.Length; i++)
        {
            Renderer r = _cachedRenderers[i];
            if (r != null)
            {
                r.SetPropertyBlock(_flashPropertyBlock);
                _hasAppliedFlashBlock = true;
            }
        }
    }

    private void CompleteFlash()
    {
        CancelFlashMotion(clearPropertyBlock: true);
    }

    private void CancelFlashMotion(bool clearPropertyBlock)
    {
        if (_flashMotionHandle.IsActive())
        {
            _flashMotionHandle.Cancel();
        }
        _flashMotionHandle = default;
        _isFlashActive = false;
        _flashElapsedForTest = 0f;

        if (clearPropertyBlock)
        {
            if (_hasAppliedFlashBlock && _cachedRenderers != null)
            {
                for (int i = 0; i < _cachedRenderers.Length; i++)
                {
                    Renderer r = _cachedRenderers[i];
                    if (r != null)
                    {
                        r.SetPropertyBlock(null);
                    }
                }
            }
            _hasAppliedFlashBlock = false;
            _lastAppliedFlashTint = default;
            _lastAppliedFlashEmission = default;
        }
    }

    private void EnsureRendererCache()
    {
        if (_cachedRenderers != null)
        {
            return;
        }

        int worldUiLayer = LayerMask.NameToLayer("WorldUI");
        Renderer[] all = GetComponentsInChildren<Renderer>(true);
        int count = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && (worldUiLayer < 0 || all[i].gameObject.layer != worldUiLayer))
            {
                count++;
            }
        }

        _cachedRenderers = new Renderer[count];
        int idx = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && (worldUiLayer < 0 || all[i].gameObject.layer != worldUiLayer))
            {
                _cachedRenderers[idx++] = all[i];
            }
        }
    }
}
