using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;
using EventStructs;

public class DamageIndicatorManager : MonoBehaviour
{
    private static DamageIndicatorManager _instance;
    public static DamageIndicatorManager Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = FindFirstObjectByType<DamageIndicatorManager>();
                if (_instance == null)
                {
                    Debug.LogError("[DamageIndicatorManager] DamageIndicatorManager가 씬에 존재하지 않습니다! GameScene의 [Managers] 구성을 확인하세요.");
                }
            }
            return _instance;
        }
    }

    [SerializeField] private DamageIndicator _indicatorPrefab;
    [SerializeField] private int _defaultPoolSize = 20;
    [SerializeField] private int _maxPoolSize = 50;

    private IObjectPool<DamageIndicator> _pool;
    private readonly HashSet<DamageIndicator> _activeIndicators = new HashSet<DamageIndicator>();
    private readonly List<DamageIndicator> _recallBuffer = new List<DamageIndicator>();

    public int ActiveIndicatorCount => _activeIndicators.Count;

    private void Awake()
    {
        if (_instance == null)
        {
            _instance = this;
            InitPool();
        }
        else if (_instance != this)
        {
            Destroy(gameObject);
        }
    }

    private void OnEnable()
    {
        Character.OnCharacterDamagedIndicator += HandleCharacterDamaged;
        Character.OnCharacterHealedIndicator += HandleCharacterHealed;
        DestructibleObject.OnAnyDamagedIndicator += HandleDestructibleDamaged;
    }

    private void OnDisable()
    {
        Character.OnCharacterDamagedIndicator -= HandleCharacterDamaged;
        Character.OnCharacterHealedIndicator -= HandleCharacterHealed;
        DestructibleObject.OnAnyDamagedIndicator -= HandleDestructibleDamaged;
        RecallAllActiveIndicators();
    }

    private void OnDestroy()
    {
        _activeIndicators.Clear();
        _recallBuffer.Clear();
        _pool = null;

        if (_instance == this)
        {
            _instance = null;
        }
    }

    private static readonly Color NormalDamageColor = new Color(1.0f, 0.3f, 0.2f);
    private static readonly Color BackstabDamageColor = new Color(1.0f, 0.84f, 0.22f);
    private static readonly Color ShieldBreakColor = new Color(0.40f, 0.90f, 1.0f);
    private static readonly Color CollisionDamageColor = new Color(1.0f, 0.62f, 0.16f);
    private static readonly Color IgnoreShieldColor = new Color(0.85f, 0.45f, 1.0f);
    private static readonly Color ShieldBlockedColor = new Color(0.58f, 0.85f, 1.0f);

    private System.Action<DamageIndicator> _onIndicatorFinishedCallback;

    private void HandleCharacterDamaged(Character character, DamageInfo info)
    {
        if (character != null && (info.damageFlags & DamageFlag.Preview) == 0)
        {
            ShowIndicator(character.transform.position, in info);
        }
    }

    private void HandleDestructibleDamaged(DestructibleObject destructible, float amount, DamageFlag flags)
    {
        if (destructible != null)
        {
            ShowIndicator(destructible.transform.position, amount, flags);
        }
    }

    private void HandleCharacterHealed(Character character, float amount)
    {
        if (character != null)
        {
            ShowHealIndicator(character.transform.position, amount);
        }
    }

    private void InitPool()
    {
        if (_onIndicatorFinishedCallback == null)
        {
            _onIndicatorFinishedCallback = OnIndicatorFinished;
        }

        _pool = new ObjectPool<DamageIndicator>(
            createFunc: () => {
                if (_indicatorPrefab == null)
                {
                    Debug.LogError("[DamageIndicatorManager] _indicatorPrefab이 바인딩되지 않았습니다! DamageIndicatorManager 프리팹을 확인하세요.", this);
                    return null;
                }
                return Instantiate(_indicatorPrefab, transform);
            },
            actionOnGet: target => {
                if (target != null) target.gameObject.SetActive(true);
            },
            actionOnRelease: target => {
                if (target != null)
                {
                    target.ResetForPool();
                    target.gameObject.SetActive(false);
                }
            },
            actionOnDestroy: target => {
                if (target != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(target.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(target.gameObject);
                    }
                }
            },
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            collectionCheck: true,
#else
            collectionCheck: false,
#endif
            defaultCapacity: _defaultPoolSize,
            maxSize: _maxPoolSize
        );

        Prewarm(_defaultPoolSize);
    }

    /// <summary>
    /// 첫 타격 시 Instantiate 스파이크를 방지하기 위해 데미지 표시기 풀을 사전 생성합니다.
    /// </summary>
    public void Prewarm(int count)
    {
        if (_pool == null || _indicatorPrefab == null || count <= 0) return;
        int clamped = Mathf.Min(count, _maxPoolSize);
        DamageIndicator[] temp = new DamageIndicator[clamped];
        int created = 0;
        for (int i = 0; i < clamped; i++)
        {
            DamageIndicator inst = _pool.Get();
            if (inst == null) break;
            temp[created++] = inst;
        }
        for (int i = 0; i < created; i++)
        {
            _pool.Release(temp[i]);
        }
    }

    /// <summary>
    /// 피격 상세 정보(DamageInfo)에 따라 배후(1.5x)·실드 파괴·충돌·관통·방어 강조 스타일을 결정론적으로 산출합니다.
    /// </summary>
    public static void ResolveDamageStyle(
        in DamageInfo info,
        out string text,
        out Color color,
        out float scale,
        out bool emphasized,
        out float punchScaleOverride)
    {
        int hpInt = Mathf.RoundToInt(info.hpDamageAmount);
        int shieldInt = Mathf.RoundToInt(info.shieldDamageAmount);
        bool hasHpDamage = info.hpDamageAmount > 0f;
        bool hasShieldDamage = info.shieldDamageAmount > 0f;
        bool isBackstab = info.isBackstab;
        bool isShieldBroken = info.isShieldBroken;
        bool isCollision = (info.damageFlags & DamageFlag.Collision) != 0;
        bool isIgnoreShield = (info.damageFlags & DamageFlag.IgnoreShield) != 0;
        bool isBlocked = info.isBlocked || (hasShieldDamage && !hasHpDamage && !isShieldBroken);

        string dmgText = hpInt.ToString();
        color = NormalDamageColor;
        scale = 1.0f;
        emphasized = false;
        punchScaleOverride = 0f;

        if (isBackstab && isShieldBroken)
        {
            text = hasHpDamage ? "배후·파괴! " + dmgText : "배후·파괴!";
            color = BackstabDamageColor;
            scale = 1.45f;
            emphasized = true;
            punchScaleOverride = 1.50f;
            return;
        }

        if (isShieldBroken && isCollision)
        {
            text = hasHpDamage ? "파괴·충돌! " + dmgText : "파괴·충돌!";
            color = ShieldBreakColor;
            scale = 1.32f;
            emphasized = true;
            punchScaleOverride = 1.45f;
            return;
        }

        if (isShieldBroken)
        {
            text = hasHpDamage ? "파괴! " + dmgText : "파괴!";
            color = ShieldBreakColor;
            scale = 1.25f;
            emphasized = true;
            punchScaleOverride = 1.42f;
            return;
        }

        // 무효화·실드 완전 흡수 경계 조건은 배후/충돌 강조보다 우선 평가하여 0피해 강조 출력을 차단
        if (isBlocked)
        {
            text = shieldInt > 0 ? "막음 " + shieldInt.ToString() : "Blocked";
            color = ShieldBlockedColor;
            scale = 0.88f;
            return;
        }

        if (!hasHpDamage)
        {
            text = "Blocked";
            color = Color.gray;
            scale = 0.8f;
            return;
        }

        if (isBackstab && isCollision)
        {
            text = "배후·충돌! " + dmgText;
            color = BackstabDamageColor;
            scale = 1.42f;
            emphasized = true;
            punchScaleOverride = 1.48f;
            return;
        }

        if (isBackstab)
        {
            text = "배후! " + dmgText;
            color = BackstabDamageColor;
            scale = 1.38f;
            emphasized = true;
            punchScaleOverride = 1.46f;
            return;
        }

        if (isCollision)
        {
            text = "충돌! " + dmgText;
            color = CollisionDamageColor;
            scale = 1.20f;
            emphasized = true;
            punchScaleOverride = 1.40f;
            return;
        }

        if (isIgnoreShield)
        {
            text = "⚡ " + dmgText;
            color = IgnoreShieldColor;
            scale = 1.05f;
            return;
        }

        text = dmgText;
    }

    /// <summary>
    /// 외부 파괴 오브젝트 등 단순 수치/플래그 기반 데미지 발생 시 호출합니다.
    /// </summary>
    public void ShowIndicator(Vector3 worldPos, float amount, DamageFlag flags)
    {
        DamageInfo info = new DamageInfo(null, null, amount, flags)
        {
            hpDamageAmount = amount
        };
        ShowIndicator(worldPos, in info);
    }

    private DamageIndicator AcquireIndicator()
    {
        if (_pool == null) return null;

        int maxAttempts = Mathf.Max(_maxPoolSize, 1) + 16;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            bool poolWasEmpty = _pool.CountInactive <= 0;
            DamageIndicator indicator = _pool.Get();
            if (indicator != null)
            {
                return indicator;
            }

            if (poolWasEmpty)
            {
                break;
            }
        }

        return null;
    }

    /// <summary>
    /// 현재 활성 상태인 미완료 데미지 인디케이터를 모두 중단하고 풀로 일괄 회수합니다.
    /// 매니저 비활성화 후 재활성화 시 트윈이 끊긴 인디케이터가 공중에 고착되는 현상을 방지합니다.
    /// </summary>
    public void RecallAllActiveIndicators()
    {
        if (_activeIndicators.Count == 0)
        {
            return;
        }

        _recallBuffer.Clear();
        foreach (DamageIndicator indicator in _activeIndicators)
        {
            _recallBuffer.Add(indicator);
        }
        _activeIndicators.Clear();

        for (int i = 0; i < _recallBuffer.Count; i++)
        {
            DamageIndicator indicator = _recallBuffer[i];
            if (indicator == null)
            {
                continue;
            }

            if (_pool != null)
            {
                _pool.Release(indicator);
            }
            else
            {
                indicator.ResetForPool();
                indicator.gameObject.SetActive(false);
            }
        }

        _recallBuffer.Clear();
    }

    /// <summary>
    /// 캐릭터 상세 피격 정보(DamageInfo) 기반으로 강조 스타일을 적용한 데미지 표시기를 생성합니다.
    /// </summary>
    public void ShowIndicator(Vector3 worldPos, in DamageInfo info)
    {
        if (_pool == null || (info.damageFlags & DamageFlag.Preview) != 0) return;
        DamageIndicator indicator = AcquireIndicator();
        if (indicator == null) return;

        ResolveDamageStyle(
            in info,
            out string text,
            out Color color,
            out float scale,
            out bool emphasized,
            out float punchScaleOverride);

        // 월드 좌표 상에 약간의 랜덤 노이즈 오프셋 추가
        Vector3 spawnPos = worldPos + new Vector3(Random.Range(-0.3f, 0.3f), Random.Range(0.8f, 1.2f), Random.Range(-0.3f, 0.3f));

        if (_onIndicatorFinishedCallback == null)
        {
            _onIndicatorFinishedCallback = OnIndicatorFinished;
        }
        _activeIndicators.Add(indicator);
        indicator.Setup(text, color, scale, spawnPos, _onIndicatorFinishedCallback, emphasized, punchScaleOverride);
    }

    public void ShowHealIndicator(Vector3 worldPos, float amount)
    {
        if (_pool == null) return;
        DamageIndicator indicator = AcquireIndicator();
        if (indicator == null) return;

        string text = "+" + Mathf.RoundToInt(amount).ToString();
        Color color = new Color(0.2f, 0.85f, 0.3f); // 초록색
        
        Vector3 spawnPos = worldPos + new Vector3(Random.Range(-0.2f, 0.2f), 1.0f, 0f);
        if (_onIndicatorFinishedCallback == null)
        {
            _onIndicatorFinishedCallback = OnIndicatorFinished;
        }
        _activeIndicators.Add(indicator);
        indicator.Setup(text, color, 1.0f, spawnPos, _onIndicatorFinishedCallback);
    }

    private void OnIndicatorFinished(DamageIndicator indicator)
    {
        if (indicator == null || !_activeIndicators.Remove(indicator))
        {
            return;
        }

        if (_pool != null)
        {
            _pool.Release(indicator);
        }
        else
        {
            indicator.ResetForPool();
            indicator.gameObject.SetActive(false);
        }
    }
}
