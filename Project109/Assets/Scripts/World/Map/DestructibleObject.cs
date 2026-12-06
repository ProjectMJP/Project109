using EventStructs;
using System;
using UnityEngine;

/// <summary>
/// 바위, 상자, 폭탄 배럴, 고대 석판 등 피격을 받아 파괴될 수 있는 경량 맵 오브젝트 컴포넌트.
/// 스스로 턴을 소모하지 않으며, 승패 판정에 영향을 주지 않는 중립(Neutral) 엔티티로 동작합니다.
/// </summary>
public class DestructibleObject : MonoBehaviour, IDamageable
{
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

    private Tile _occupiedTile;
    public Tile occupiedTile => _occupiedTile;

    private void Awake()
    {
        if (_curHealth <= 0f && _maxHealth > 0f)
        {
            _curHealth = _maxHealth;
        }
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

        float damage = info.finalDamageAmount > 0f ? info.finalDamageAmount : info.baseDamageAmount;
        _curHealth = Mathf.Max(0f, _curHealth - damage);

        OnHealthChanged?.Invoke(this, _curHealth);

        // 데미지 플로팅 텍스트 표시 (이벤트로 UI 계층에 위임)
        OnAnyDamagedIndicator?.Invoke(this, damage, info.damageFlags);

        if (isDead)
        {
            DestroyObject();
        }
    }

    /// <summary>
    /// 오브젝트 파괴 처리 (바인딩 타일 점유 해제 및 Walkable 복구, OnDestroyed 이벤트 발행, 게임오브젝트 파괴)
    /// </summary>
    protected virtual void DestroyObject()
    {
        // 1. 바인딩된 타일이 있으면 점유를 먼저 해제한 뒤 지형을 Walkable로 복구하여
        //    지형 변경 이벤트 구독자(BattleManager.RefreshAllEnemyIntents 등)가 최신 상태를 읽도록 보장
        if (_occupiedTile != null)
        {
            Tile tile = _occupiedTile;
            _occupiedTile = null;
            if (tile.occupyingDestructible == this)
            {
                tile.occupyingDestructible = null;
            }
            if (tile.terrainType == TerrainType.Obstacle)
            {
                tile.terrainType = TerrainType.Walkable;
            }
        }

        // 2. 파괴 이벤트 발행 (StageManager가 구독하여 보상 드롭 등 후속 처리)
        OnDestroyed?.Invoke(this);

        // 3. 게임 오브젝트 파괴 (EditMode 안전 처리)
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            DestroyImmediate(gameObject);
            return;
        }
#endif
        Destroy(gameObject);
    }
}
