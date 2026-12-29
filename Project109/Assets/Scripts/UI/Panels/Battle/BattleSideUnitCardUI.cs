using System.Collections.Generic;
using EventStructs;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 전투 화면 좌·우 사이드 유닛 상세 HUD에 표시되는 개별 유닛 상태 카드 뷰입니다.
/// 초상화, 적 행동 예고 배지, 이름, 수치 포함 HP/Shield·Stamina 게이지, 버프/디버프 아이콘 행을 표시하며
/// 카드 호버 시 3방향 상호 하이라이트와 화면 중앙 방향 툴팁 배치를, 일반 모드 좌클릭 시 유닛 방향 회전을 제공합니다.
/// </summary>
public class BattleSideUnitCardUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    private static readonly Color ColorBorderPlayerTeam = new Color(0.28f, 0.62f, 1f, 1f);
    private static readonly Color ColorBgPlayerTeam = new Color(0.11f, 0.17f, 0.28f, 0.92f);

    private static readonly Color ColorBorderEnemyTeam = new Color(0.95f, 0.30f, 0.28f, 1f);
    private static readonly Color ColorBgEnemyTeam = new Color(0.25f, 0.11f, 0.13f, 0.92f);

    private static readonly Color ColorBorderCurrentTurn = new Color(1f, 0.82f, 0.22f, 1f);
    private static readonly Color ColorBorderHighlighted = new Color(1f, 0.94f, 0.42f, 1f);

    private static readonly Color ColorPortraitPlayer = new Color(0.45f, 0.82f, 1f, 0.92f);
    private static readonly Color ColorPortraitEnemy = new Color(1f, 0.48f, 0.45f, 0.92f);

    [Header("Card Frame References")]
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Image borderImage;
    [SerializeField] private GameObject highlightFrameObj;

    [Header("Portrait & Intent References")]
    [SerializeField] private Image portraitImage;
    [SerializeField] private GameObject intentBadgeObj;
    [SerializeField] private Image intentIconImage;
    [SerializeField] private TMP_Text intentValueText;

    [Header("Stats & Gauges References")]
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private GaugeUI healthGaugeUI;
    [SerializeField] private GaugeUI staminaGaugeUI;

    [Header("Effect Row References")]
    [SerializeField] private Transform effectRowContainer;
    [SerializeField] private CharacterEffectItemUI effectItemPrefab;

    [Header("Damage Preview References")]
    [SerializeField] private GameObject backAttackTagObj;
    [SerializeField] private TMP_Text backAttackTagText;

    private readonly List<CharacterEffectItemUI> _activeEffectItems = new List<CharacterEffectItemUI>(8);
    private readonly List<CharacterEffectItemUI> _activeUnitTagItems = new List<CharacterEffectItemUI>(4);
    private readonly List<CharacterEffectItemUI> _pooledEffectItems = new List<CharacterEffectItemUI>(8);
    private readonly List<TooltipData> _unitTagTooltipBuffer = new List<TooltipData>(4);

    private ICharacterController _boundController;
    private Character _boundCharacter;
    private bool _isPlayerSide;
    private bool _isCurrentTurn;
    private bool _isHighlighted;
    private bool _isPointerHovering;
    private bool _hasShownUnitTagTooltip;
    private bool _isSubscribed;

    public Character BoundCharacter => _boundCharacter;
    public ICharacterController BoundController => _boundController;
    public bool IsPlayerSide => _isPlayerSide;
    public bool IsCurrentTurn => _isCurrentTurn;
    public bool IsHighlighted => _isHighlighted;
    public IReadOnlyList<CharacterEffectItemUI> ActiveEffectItems => _activeEffectItems;
    public IReadOnlyList<CharacterEffectItemUI> ActiveUnitTagItems => _activeUnitTagItems;
    public bool IsDamagePreviewActive => healthGaugeUI != null && healthGaugeUI.IsDamagePreviewActive;
    public bool IsStaminaPreviewActive => staminaGaugeUI != null && staminaGaugeUI.IsDamagePreviewActive;
    public bool IsBackAttackTagVisible => backAttackTagObj != null && backAttackTagObj.activeSelf;
    public string HealthDisplayText => healthGaugeUI != null ? healthGaugeUI.CurrentDisplayText : string.Empty;
    public string StaminaDisplayText => staminaGaugeUI != null ? staminaGaugeUI.CurrentDisplayText : string.Empty;
    public string BackAttackTagDisplayText => backAttackTagText != null ? backAttackTagText.text : string.Empty;

    private void Awake()
    {
        if (highlightFrameObj != null)
        {
            highlightFrameObj.SetActive(false);
        }

        if (intentBadgeObj != null)
        {
            intentBadgeObj.SetActive(false);
        }

        if (backAttackTagObj != null)
        {
            backAttackTagObj.SetActive(false);
        }

        if (healthGaugeUI != null)
        {
            healthGaugeUI.SetTextVisible(true);
            healthGaugeUI.ClearDamagePreview();
        }

        if (staminaGaugeUI != null)
        {
            staminaGaugeUI.SetTextVisible(true);
            staminaGaugeUI.ClearDamagePreview();
        }
    }

    private void OnDisable()
    {
        ClearPointerHover();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    /// <summary>
    /// 전투원 컨트롤러와 진영 정보를 카드에 바인딩하고 이벤트를 구독합니다.
    /// 동일 캐릭터/컨트롤러 재바인딩 시에는 호버 상태를 유지한 채 시각 정보만 갱신합니다.
    /// </summary>
    public void Bind(ICharacterController controller, bool isPlayerSide)
    {
        if (controller == null || controller.controlledCharacter == null)
        {
            Unbind();
            return;
        }

        if (ReferenceEquals(_boundController, controller) &&
            _boundCharacter == controller.controlledCharacter &&
            _isPlayerSide == isPlayerSide)
        {
            RefreshAll();
            return;
        }

        Unbind();

        _boundController = controller;
        _boundCharacter = controller.controlledCharacter;
        _isPlayerSide = isPlayerSide;

        ApplyTeamVisuals();
        ApplyNameAndPortrait();
        SubscribeCharacterEvents();
        RefreshAll();
    }

    /// <summary>
    /// 이벤트 구독 해제, 호버 초기화, 이펙트 아이콘 풀 반납 후 바인딩 참조를 정리합니다.
    /// </summary>
    public void Unbind()
    {
        ClearPointerHover();
        UnsubscribeCharacterEvents();
        ReturnAllEffectItemsToPool();

        _boundController = null;
        _boundCharacter = null;
        _isCurrentTurn = false;
        _isHighlighted = false;
        _isStaminaCostPreviewActive = false;
        _staminaPreviewCost = 0;
        _hasCachedPreviewText = false;
        _hasCachedStaminaPreviewText = false;
        _hasCachedIntent = false;
        _cachedIntentValid = false;
        _cachedIntentType = EnemyIntentType.None;
        _cachedIntentValue = 0;

        if (highlightFrameObj != null)
        {
            highlightFrameObj.SetActive(false);
        }

        if (intentBadgeObj != null)
        {
            intentBadgeObj.SetActive(false);
        }

        if (backAttackTagObj != null)
        {
            backAttackTagObj.SetActive(false);
        }

        if (healthGaugeUI != null)
        {
            healthGaugeUI.ClearDamagePreview();
        }

        if (staminaGaugeUI != null)
        {
            staminaGaugeUI.ClearDamagePreview();
        }
    }

    /// <summary>
    /// 현재 턴 진행 여부 표시를 갱신합니다.
    /// </summary>
    public void SetCurrentTurn(bool isCurrentTurn)
    {
        _isCurrentTurn = isCurrentTurn;
        ApplyBorderColor();
    }

    /// <summary>
    /// 3방향 상호 하이라이트 강조 프레임 및 테두리 색상을 설정합니다.
    /// </summary>
    public void SetHighlighted(bool highlighted)
    {
        _isHighlighted = highlighted;
        if (highlightFrameObj != null)
        {
            highlightFrameObj.SetActive(highlighted);
        }
        ApplyBorderColor();
    }

    /// <summary>
    /// 이동 타일 호버 등으로 인한 예상 스태미나 소모량 미리보기(깎임 게이지 바 + 수치 텍스트)를 설정합니다.
    /// </summary>
    public void SetStaminaCostPreview(int staminaCost)
    {
        if (staminaCost <= 0)
        {
            ClearStaminaCostPreview();
            return;
        }

        if (_isStaminaCostPreviewActive && _staminaPreviewCost == staminaCost)
        {
            return;
        }

        _isStaminaCostPreviewActive = true;
        _staminaPreviewCost = staminaCost;
        RefreshStamina();
    }

    /// <summary>
    /// 스태미나 소모량 미리보기를 해제하고 기본 스태미나 표시로 복원합니다.
    /// </summary>
    public void ClearStaminaCostPreview()
    {
        bool hadState = _isStaminaCostPreviewActive || _staminaPreviewCost != 0 || _hasCachedStaminaPreviewText;
        _isStaminaCostPreviewActive = false;
        _staminaPreviewCost = 0;
        _hasCachedStaminaPreviewText = false;

        if (!hadState)
        {
            if (staminaGaugeUI != null && staminaGaugeUI.IsDamagePreviewActive)
            {
                staminaGaugeUI.ClearDamagePreview();
            }
            return;
        }

        if (_boundCharacter != null)
        {
            RefreshStamina();
        }
        else if (staminaGaugeUI != null)
        {
            staminaGaugeUI.ClearDamagePreview();
        }
    }

    /// <summary>
    /// 체력/실드, 스태미나, 행동 예고, 이펙트 목록을 모두 최신 상태로 갱신합니다.
    /// </summary>
    public void RefreshAll()
    {
        if (_boundCharacter == null) return;

        RefreshHealth();
        RefreshStamina();
        RefreshIntent();
        RebuildEffects();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (_boundCharacter == null) return;

        _isPointerHovering = true;
        if (BattleSideUnitHUDPanel.Instance != null)
        {
            BattleSideUnitHUDPanel.Instance.NotifyCardPointerEnter(this);
        }

        ShowUnitTagTooltipsIfAny();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        ClearPointerHover();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (_boundCharacter == null) return;
        if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;

        if (BattleSideUnitHUDPanel.Instance != null)
        {
            BattleSideUnitHUDPanel.Instance.NotifyCardClicked(this);
        }
    }

    private void ShowUnitTagTooltipsIfAny()
    {
        _unitTagTooltipBuffer.Clear();
        TooltipManager.AppendUnitTagTooltips(_boundCharacter, _unitTagTooltipBuffer);
        if (_unitTagTooltipBuffer.Count == 0)
        {
            return;
        }

        if (TooltipManager.Instance != null)
        {
            TooltipManager.Instance.ShowTooltips(_unitTagTooltipBuffer, transform as RectTransform, TooltipPlacementMode.HorizontalInward);
            _hasShownUnitTagTooltip = true;
        }
    }

    private void ClearPointerHover()
    {
        if (_hasShownUnitTagTooltip)
        {
            _hasShownUnitTagTooltip = false;
            if (TooltipManager.HasInstance && TooltipManager.Instance.gameObject.activeSelf)
            {
                TooltipManager.Instance.HideTooltip();
            }
        }

        if (!_isPointerHovering) return;
        _isPointerHovering = false;

        if (BattleSideUnitHUDPanel.Instance != null)
        {
            BattleSideUnitHUDPanel.Instance.NotifyCardPointerExit(this);
        }
    }

    private void SubscribeCharacterEvents()
    {
        if (_boundCharacter == null || _isSubscribed) return;

        _boundCharacter.OnCharacterHealthChanged -= HandleHealthOrShieldChanged;
        _boundCharacter.OnCharacterHealthChanged += HandleHealthOrShieldChanged;

        _boundCharacter.OnCharacterShieldChanged -= HandleHealthOrShieldChanged;
        _boundCharacter.OnCharacterShieldChanged += HandleHealthOrShieldChanged;

        _boundCharacter.OnCharacterStaminaChanged -= HandleStaminaChanged;
        _boundCharacter.OnCharacterStaminaChanged += HandleStaminaChanged;

        _boundCharacter.OnIntentChanged -= HandleIntentChanged;
        _boundCharacter.OnIntentChanged += HandleIntentChanged;

        _boundCharacter.OnDamagePreviewChanged -= HandleDamagePreviewChanged;
        _boundCharacter.OnDamagePreviewChanged += HandleDamagePreviewChanged;

        if (_boundCharacter.effectManager != null)
        {
            _boundCharacter.effectManager.OnEffectAdded -= HandleEffectAdded;
            _boundCharacter.effectManager.OnEffectAdded += HandleEffectAdded;

            _boundCharacter.effectManager.OnEffectStacked -= HandleEffectStacked;
            _boundCharacter.effectManager.OnEffectStacked += HandleEffectStacked;

            _boundCharacter.effectManager.OnEffectRemoved -= HandleEffectRemoved;
            _boundCharacter.effectManager.OnEffectRemoved += HandleEffectRemoved;

            _boundCharacter.effectManager.OnEffectDurationChanged -= HandleEffectDurationChanged;
            _boundCharacter.effectManager.OnEffectDurationChanged += HandleEffectDurationChanged;
        }

        _isSubscribed = true;
    }

    private void UnsubscribeCharacterEvents()
    {
        if (!_isSubscribed || _boundCharacter == null)
        {
            _isSubscribed = false;
            return;
        }

        _boundCharacter.OnCharacterHealthChanged -= HandleHealthOrShieldChanged;
        _boundCharacter.OnCharacterShieldChanged -= HandleHealthOrShieldChanged;
        _boundCharacter.OnCharacterStaminaChanged -= HandleStaminaChanged;
        _boundCharacter.OnIntentChanged -= HandleIntentChanged;
        _boundCharacter.OnDamagePreviewChanged -= HandleDamagePreviewChanged;

        if (_boundCharacter.effectManager != null)
        {
            _boundCharacter.effectManager.OnEffectAdded -= HandleEffectAdded;
            _boundCharacter.effectManager.OnEffectStacked -= HandleEffectStacked;
            _boundCharacter.effectManager.OnEffectRemoved -= HandleEffectRemoved;
            _boundCharacter.effectManager.OnEffectDurationChanged -= HandleEffectDurationChanged;
        }

        _isSubscribed = false;
    }

    private void HandleHealthOrShieldChanged(Character character)
    {
        RefreshHealth();
    }

    private void HandleStaminaChanged(Character character)
    {
        RefreshStamina();
    }

    private void HandleIntentChanged(EnemyIntentInfo intent)
    {
        RefreshIntent();
    }

    private void HandleDamagePreviewChanged(DamagePreviewInfo preview)
    {
        RefreshHealth();
        RefreshBackAttackTag(in preview);
    }

    private void HandleEffectAdded(Effect effect)
    {
        if (effect == null || effectRowContainer == null) return;

        CharacterEffectItemUI existing = FindActiveEffectItem(effect);
        if (existing != null)
        {
            existing.Refresh();
            return;
        }

        CharacterEffectItemUI item = AcquireEffectItem();
        if (item == null) return;

        item.Setup(effect);
        _activeEffectItems.Add(item);
    }

    private void HandleEffectStacked(Effect effect)
    {
        if (effect == null) return;

        CharacterEffectItemUI existing = FindActiveEffectItem(effect);
        if (existing != null)
        {
            existing.Refresh();
        }
        else
        {
            HandleEffectAdded(effect);
        }
    }

    private void HandleEffectRemoved(Effect effect)
    {
        if (effect == null) return;

        for (int i = _activeEffectItems.Count - 1; i >= 0; i--)
        {
            CharacterEffectItemUI item = _activeEffectItems[i];
            if (item != null && item.TargetEffect == effect)
            {
                _activeEffectItems.RemoveAt(i);
                ReturnEffectItemToPool(item);
                return;
            }
        }
    }

    private void HandleEffectDurationChanged(Effect effect)
    {
        if (effect == null) return;

        CharacterEffectItemUI existing = FindActiveEffectItem(effect);
        if (existing != null)
        {
            existing.RefreshCooldownGauge();
        }
    }

    private void RefreshHealth()
    {
        if (_boundCharacter == null || healthGaugeUI == null) return;

        healthGaugeUI.SetTextVisible(true);

        float maxHp = (_boundCharacter.curCharacterStat != null && _boundCharacter.curCharacterStat.maxHealth > 0f)
            ? _boundCharacter.curCharacterStat.maxHealth
            : Mathf.Max(1f, _boundCharacter.curHealth);
        float rate = maxHp > 0f ? Mathf.Clamp01(_boundCharacter.curHealth / maxHp) : 0f;

        int curHp = (_boundCharacter.curHealth >= maxHp)
            ? Mathf.RoundToInt(_boundCharacter.curHealth)
            : Mathf.CeilToInt(_boundCharacter.curHealth);
        int maxHpInt = Mathf.RoundToInt(maxHp);
        int shieldVal = _boundCharacter.shield > 0f ? Mathf.CeilToInt(_boundCharacter.shield) : 0;

        healthGaugeUI.SetGaugeColor(_boundCharacter.shield > 0f ? UIConstants.COLOR_SHIELD : UIConstants.COLOR_HEALTH);

        DamagePreviewInfo preview = _boundCharacter.CurrentDamagePreview;
        if (preview.isValid)
        {
            healthGaugeUI.Refresh(rate);
            healthGaugeUI.SetDamagePreview(
                _boundCharacter.curHealth,
                maxHp,
                _boundCharacter.shield,
                preview.expectedDamage,
                out int remainingHpInt,
                out _,
                out int shieldDamageInt,
                out _);

            if (!_hasCachedPreviewText ||
                _cachedPreviewCurHp != curHp ||
                _cachedPreviewShield != shieldVal ||
                _cachedPreviewExpectedDmg != preview.expectedDamage ||
                _cachedPreviewShieldDmg != shieldDamageInt ||
                _cachedPreviewRemainHp != remainingHpInt)
            {
                _hasCachedPreviewText = true;
                _cachedPreviewCurHp = curHp;
                _cachedPreviewShield = shieldVal;
                _cachedPreviewExpectedDmg = preview.expectedDamage;
                _cachedPreviewShieldDmg = shieldDamageInt;
                _cachedPreviewRemainHp = remainingHpInt;

                string previewText;
                if (shieldVal <= 0)
                {
                    previewText = $"{curHp} → {remainingHpInt} (-{preview.expectedDamage})";
                }
                else if (shieldVal > shieldDamageInt)
                {
                    previewText = $"({shieldVal}→{shieldVal - shieldDamageInt}) {curHp} (-{preview.expectedDamage})";
                }
                else
                {
                    previewText = $"({shieldVal}→0) {curHp}→{remainingHpInt} (-{preview.expectedDamage})";
                }

                healthGaugeUI.SetText(previewText);
            }
            RefreshBackAttackTag(in preview);
        }
        else
        {
            _hasCachedPreviewText = false;
            healthGaugeUI.ClearDamagePreview();
            healthGaugeUI.RefreshNumeric(rate, curHp, maxHpInt, shieldVal);
            RefreshBackAttackTag(in preview);
        }
    }

    private const int MaxPooledEffectItems = 24;
    private bool _hasCachedPreviewText;
    private int _cachedPreviewCurHp;
    private int _cachedPreviewShield;
    private int _cachedPreviewExpectedDmg;
    private int _cachedPreviewShieldDmg;
    private int _cachedPreviewRemainHp;
    private bool _isStaminaCostPreviewActive;
    private int _staminaPreviewCost;
    private bool _hasCachedStaminaPreviewText;
    private int _cachedStaminaPreviewCur;
    private int _cachedStaminaPreviewCost;
    private int _cachedStaminaPreviewRemain;
    private bool _hasCachedIntent;
    private bool _cachedIntentValid;
    private EnemyIntentType _cachedIntentType;
    private int _cachedIntentValue;

    private void RefreshBackAttackTag(in DamagePreviewInfo preview)
    {
        if (backAttackTagObj == null)
        {
            return;
        }

        bool show = preview.isValid && preview.IsBackstab;
        backAttackTagObj.SetActive(show);
        if (show && backAttackTagText != null)
        {
            backAttackTagText.text = "BACK ATTACK";
        }
    }

    private void RefreshStamina()
    {
        if (_boundCharacter == null || staminaGaugeUI == null) return;

        staminaGaugeUI.SetTextVisible(true);

        float maxStamina = (_boundCharacter.curCharacterStat != null && _boundCharacter.curCharacterStat.maxStamina > 0f)
            ? Mathf.Round(_boundCharacter.curCharacterStat.maxStamina)
            : Mathf.Max(1f, _boundCharacter.CurStaminaInt);
        float rate = maxStamina > 0f ? Mathf.Clamp01(_boundCharacter.EffectiveChargedStamina / maxStamina) : 0f;

        int curStam = _boundCharacter.CurStaminaInt;
        int maxStamInt = Mathf.RoundToInt(maxStamina);

        staminaGaugeUI.SetGaugeColor(UIConstants.COLOR_STAMINA);

        if (_isStaminaCostPreviewActive && _staminaPreviewCost > 0)
        {
            staminaGaugeUI.Refresh(rate);
            staminaGaugeUI.SetStaminaCostPreview(
                _boundCharacter.EffectiveChargedStamina,
                maxStamina,
                curStam,
                _staminaPreviewCost,
                out int remainingStamInt);

            if (!_hasCachedStaminaPreviewText ||
                _cachedStaminaPreviewCur != curStam ||
                _cachedStaminaPreviewCost != _staminaPreviewCost ||
                _cachedStaminaPreviewRemain != remainingStamInt)
            {
                _hasCachedStaminaPreviewText = true;
                _cachedStaminaPreviewCur = curStam;
                _cachedStaminaPreviewCost = _staminaPreviewCost;
                _cachedStaminaPreviewRemain = remainingStamInt;
                staminaGaugeUI.SetText($"{curStam} → {remainingStamInt} (-{_staminaPreviewCost})");
            }
            return;
        }

        _hasCachedStaminaPreviewText = false;
        staminaGaugeUI.ClearDamagePreview();
        staminaGaugeUI.RefreshNumeric(rate, curStam, maxStamInt);
    }

    private void RefreshIntent()
    {
        if (intentBadgeObj == null) return;

        bool valid = false;
        EnemyIntentType intentType = EnemyIntentType.None;
        int intentValue = 0;

        if (!_isPlayerSide && _boundCharacter != null)
        {
            EnemyIntentInfo intent = _boundCharacter.CurrentIntent;
            if (intent.isValid && intent.intentType != EnemyIntentType.None)
            {
                valid = true;
                intentType = intent.intentType;
                intentValue = intent.estimatedValue;
            }
        }

        if (_hasCachedIntent &&
            _cachedIntentValid == valid &&
            _cachedIntentType == intentType &&
            _cachedIntentValue == intentValue)
        {
            return;
        }

        _hasCachedIntent = true;
        _cachedIntentValid = valid;
        _cachedIntentType = intentType;
        _cachedIntentValue = intentValue;

        if (valid)
        {
            intentBadgeObj.SetActive(true);

            if (intentIconImage != null)
            {
                Sprite iconSprite = IntentIconProvider.GetIntentIcon(intentType);
                intentIconImage.sprite = iconSprite;
                intentIconImage.color = IntentIconProvider.GetIntentColor(intentType);
                intentIconImage.enabled = iconSprite != null;
            }

            if (intentValueText != null)
            {
                if (intentValue > 0)
                {
                    intentValueText.text = intentValue.ToString();
                    intentValueText.gameObject.SetActive(true);
                }
                else
                {
                    intentValueText.gameObject.SetActive(false);
                }
            }
            return;
        }

        intentBadgeObj.SetActive(false);
    }

    private void RebuildEffects()
    {
        ReturnAllEffectItemsToPool();

        if (_boundCharacter == null || effectRowContainer == null)
        {
            return;
        }

        IReadOnlyList<UnitTag> unitTags = _boundCharacter.AttachedUnitTags;
        if (unitTags != null)
        {
            for (int i = 0; i < unitTags.Count; i++)
            {
                UnitTag unitTag = unitTags[i];
                if (unitTag == null) continue;

                CharacterEffectItemUI tagItem = AcquireEffectItem();
                if (tagItem == null) break;

                tagItem.SetupUnitTag(unitTag);
                _activeUnitTagItems.Add(tagItem);
            }
        }

        if (_boundCharacter.effectManager == null)
        {
            return;
        }

        IReadOnlyList<Effect> effects = _boundCharacter.effectManager.GetEffects();
        if (effects == null) return;

        for (int i = 0; i < effects.Count; i++)
        {
            Effect effect = effects[i];
            if (effect == null) continue;

            CharacterEffectItemUI item = AcquireEffectItem();
            if (item == null) break;

            item.Setup(effect);
            _activeEffectItems.Add(item);
        }
    }

    private CharacterEffectItemUI FindActiveEffectItem(Effect effect)
    {
        for (int i = 0; i < _activeEffectItems.Count; i++)
        {
            CharacterEffectItemUI item = _activeEffectItems[i];
            if (item != null && item.TargetEffect == effect)
            {
                return item;
            }
        }
        return null;
    }

    private CharacterEffectItemUI AcquireEffectItem()
    {
        if (effectRowContainer == null) return null;

        CharacterEffectItemUI item = null;
        for (int i = _pooledEffectItems.Count - 1; i >= 0; i--)
        {
            CharacterEffectItemUI candidate = _pooledEffectItems[i];
            _pooledEffectItems.RemoveAt(i);
            if (candidate != null)
            {
                item = candidate;
                break;
            }
        }

        if (item == null)
        {
            GameObject prefabObj = null;
            if (effectItemPrefab != null)
            {
                prefabObj = effectItemPrefab.gameObject;
            }
            else if (AssetCacheManager.instance != null &&
                AssetCacheManager.instance.TryGetUI(UIConstants.PREFAB_CHARACTER_EFFECT_ITEM, out GameObject cachedPrefab))
            {
                prefabObj = cachedPrefab;
            }

            if (prefabObj == null)
            {
                Debug.LogError($"[BattleSideUnitCardUI] effectItemPrefab({UIConstants.PREFAB_CHARACTER_EFFECT_ITEM})을 찾을 수 없습니다.", this);
                return null;
            }

            GameObject go = Instantiate(prefabObj, effectRowContainer, false);
            item = go.GetComponent<CharacterEffectItemUI>();
            if (item == null)
            {
                Debug.LogError($"[BattleSideUnitCardUI] 프리팹({prefabObj.name})에 필수 CharacterEffectItemUI 컴포넌트가 누락되었습니다.", go);
                if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
                return null;
            }

            // WorldUI(Layer 11) 프리팹을 Screen Space Canvas(Layer 5 UI) 레이어로 이동시켜 정상 렌더링/레이캐스트 보장 (신규 생성 시 1회)
            UIManager.SetLayerRecursively(item.gameObject, gameObject.layer);

            // 이펙트 아이콘 호버 시 카드 RectTransform을 기준으로 화면 중앙 방향(HorizontalInward) 툴팁 배치 (신규 생성 시 1회)
            TooltipTrigger trigger = item.GetComponent<TooltipTrigger>();
            if (trigger != null)
            {
                trigger.ConfigureAnchor(transform as RectTransform, TooltipPlacementMode.HorizontalInward);
            }
        }

        if (item.transform.parent != effectRowContainer)
        {
            item.transform.SetParent(effectRowContainer, false);
        }
        item.transform.SetAsLastSibling();

        if (item.gameObject.layer != gameObject.layer)
        {
            UIManager.SetLayerRecursively(item.gameObject, gameObject.layer);
        }

        item.gameObject.SetActive(true);
        return item;
    }

    private void ReturnEffectItemToPool(CharacterEffectItemUI item)
    {
        if (item == null) return;
        item.ResetForPool();
        if (_pooledEffectItems.Count >= MaxPooledEffectItems)
        {
            if (item.gameObject != null)
            {
                if (Application.isPlaying) Destroy(item.gameObject); else DestroyImmediate(item.gameObject);
            }
            return;
        }
        if (item.gameObject != null)
        {
            item.gameObject.SetActive(false);
        }
        _pooledEffectItems.Add(item);
    }

    private void ReturnAllEffectItemsToPool()
    {
        for (int i = _activeEffectItems.Count - 1; i >= 0; i--)
        {
            ReturnEffectItemToPool(_activeEffectItems[i]);
        }
        _activeEffectItems.Clear();

        for (int i = _activeUnitTagItems.Count - 1; i >= 0; i--)
        {
            ReturnEffectItemToPool(_activeUnitTagItems[i]);
        }
        _activeUnitTagItems.Clear();
    }

    private void ApplyTeamVisuals()
    {
        if (backgroundImage != null)
        {
            backgroundImage.color = _isPlayerSide ? ColorBgPlayerTeam : ColorBgEnemyTeam;
        }
        ApplyBorderColor();
    }

    private void ApplyBorderColor()
    {
        if (borderImage == null) return;

        if (_isHighlighted)
        {
            borderImage.color = ColorBorderHighlighted;
        }
        else if (_isCurrentTurn)
        {
            borderImage.color = ColorBorderCurrentTurn;
        }
        else
        {
            borderImage.color = _isPlayerSide ? ColorBorderPlayerTeam : ColorBorderEnemyTeam;
        }
    }

    private void ApplyNameAndPortrait()
    {
        if (nameText != null)
        {
            nameText.text = BattleUnitPortraitProvider.ResolveDisplayName(_boundController, _boundCharacter);
        }

        Color fallbackTint = _isPlayerSide ? ColorPortraitPlayer : ColorPortraitEnemy;
        BattleUnitPortraitProvider.ApplyPortraitVisual(
            portraitImage,
            _boundController,
            _boundCharacter,
            _isPlayerSide,
            fallbackTint);
    }
}
