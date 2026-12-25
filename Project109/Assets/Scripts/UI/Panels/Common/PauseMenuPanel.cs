using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ESC 또는 TopHUD 일시정지 버튼으로 호출되는 공용 시스템 메뉴 패널입니다.
/// 게임 복귀, 카드/유물 도감 열람, 게임 설정(볼륨/화면 모드), 안전 저장 후 타이틀 귀환을 제공합니다.
/// </summary>
public class PauseMenuPanel : UIPanelBase
{
    private const string PREF_MASTER_VOLUME = "Settings_MasterVolume";
    private const string PREF_FULLSCREEN = "Settings_FullScreen";

    private enum ViewMode
    {
        Main,
        Settings,
        RelicCompendium
    }

    [Header("Window Layout")]
    [SerializeField] private RectTransform windowFrameRect;
    [SerializeField] private Vector2 defaultWindowSize = new Vector2(460f, 520f);
    [SerializeField] private Vector2 inDungeonWindowSize = new Vector2(460f, 588f);
    [SerializeField] private Vector2 settingsWindowSize = new Vector2(460f, 640f);
    [SerializeField] private Vector2 relicCompendiumWindowSize = new Vector2(1420f, 840f);

    [Header("Sub-View Containers")]
    [SerializeField] private GameObject mainMenuGroup;
    [SerializeField] private GameObject settingsGroup;
    [SerializeField] private GameObject relicCompendiumGroup;

    [Header("Header & Feedback")]
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI statusMessageText;

    [Header("Main Menu Buttons")]
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button compendiumButton;
    [SerializeField] private Button relicCompendiumButton;
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button abandonRunButton;
    [SerializeField] private Button returnToTitleButton;

    [Header("Settings Controls")]
    [SerializeField] private Slider masterVolumeSlider;
    [SerializeField] private TextMeshProUGUI masterVolumeValueText;
    [SerializeField] private Slider bgmVolumeSlider;
    [SerializeField] private TextMeshProUGUI bgmVolumeValueText;
    [SerializeField] private Slider sfxVolumeSlider;
    [SerializeField] private TextMeshProUGUI sfxVolumeValueText;
    [SerializeField] private Toggle fullScreenToggle;
    [SerializeField] private TextMeshProUGUI fullScreenStatusText;
    [SerializeField] private Toggle tooltipToggle;
    [SerializeField] private TextMeshProUGUI tooltipStatusText;
    [SerializeField] private Toggle hotkeyHintToggle;
    [SerializeField] private TextMeshProUGUI hotkeyHintStatusText;
    [SerializeField] private Slider shakeStrengthSlider;
    [SerializeField] private TextMeshProUGUI shakeStrengthLabelText;
    [SerializeField] private TextMeshProUGUI shakeStrengthValueText;
    [SerializeField] private Toggle reduceFlashingToggle;
    [SerializeField] private TextMeshProUGUI reduceFlashingLabelText;
    [SerializeField] private TextMeshProUGUI reduceFlashingStatusText;
    [SerializeField] private Toggle reduceCameraMotionToggle;
    [SerializeField] private TextMeshProUGUI reduceCameraMotionLabelText;
    [SerializeField] private TextMeshProUGUI reduceCameraMotionStatusText;
    [SerializeField] private Button settingsBackButton;

    [Header("Relic Compendium Controls")]
    [SerializeField] private Transform relicListContent;
    [SerializeField] private RelicCompendiumItemUI relicRowPrefab;
    [SerializeField] private TextMeshProUGUI relicCountText;
    [SerializeField] private Button relicBackButton;

    [Header("Relic Filter & Sort Controls")]
    [SerializeField] private GameObject relicFilterSortBarRoot;
    [SerializeField] private Button relicRarityFilterButton;
    [SerializeField] private TextMeshProUGUI relicRarityFilterText;
    [SerializeField] private Button relicObtainSourceFilterButton;
    [SerializeField] private TextMeshProUGUI relicObtainSourceFilterText;
    [SerializeField] private Button relicSortCriteriaButton;
    [SerializeField] private TextMeshProUGUI relicSortCriteriaText;
    [SerializeField] private Button relicSortDirectionButton;
    [SerializeField] private TextMeshProUGUI relicSortDirectionText;

    private readonly List<RelicData> _filteredCompendiumRelics = new List<RelicData>();
    private readonly List<GameObject> _spawnedRelicRows = new List<GameObject>();

    private CardDeckViewPanel _openedDeckPanel;
    private bool _listenersBound;
    private bool _relicFilterListenersBound;
    private bool _isTransitioning;
    private bool _isSyncingSettingsUI;
    private bool _isTimePaused;
    private ViewMode _currentViewMode = ViewMode.Main;
    private Vector2 _currentDesiredWindowSize;

    private CompendiumRelicRarityFilter _relicRarityFilter = CompendiumRelicRarityFilter.All;
    private CompendiumRelicObtainSourceFilter _relicObtainSourceFilter = CompendiumRelicObtainSourceFilter.All;
    private CompendiumRelicSortCriteria _relicSortCriteria = CompendiumRelicSortCriteria.Rarity;
    private bool _isRelicSortAscending = true;

    public CompendiumRelicRarityFilter CurrentRelicRarityFilter => _relicRarityFilter;
    public CompendiumRelicObtainSourceFilter CurrentRelicObtainSourceFilter => _relicObtainSourceFilter;
    public CompendiumRelicSortCriteria CurrentRelicSortCriteria => _relicSortCriteria;
    public bool IsRelicSortAscending => _isRelicSortAscending;
    public int TotalCompendiumRelicCount => CompendiumCatalogService.GetRelics().Count;
    public int DisplayedRelicCount => _filteredCompendiumRelics.Count;
    public IReadOnlyList<RelicData> CurrentDisplayedRelics => _filteredCompendiumRelics;
    public IReadOnlyList<Card> CachedCompendiumCards => CompendiumCatalogService.CachedCards;

    public override bool CanCloseByCancel => true;
    public override bool DestroyOnClose => false;
    public bool IsSubViewOpen => _currentViewMode != ViewMode.Main;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ApplySavedSettingsOnStartup()
    {
        if (PlayerPrefs.HasKey(PREF_MASTER_VOLUME))
        {
            AudioManager.SetMasterVolume(PlayerPrefs.GetFloat(PREF_MASTER_VOLUME, 1f), savePrefs: false);
        }

        if (PlayerPrefs.HasKey(PREF_FULLSCREEN))
        {
            bool fullScreen = PlayerPrefs.GetInt(PREF_FULLSCREEN, Screen.fullScreen ? 1 : 0) == 1;
            if (Screen.fullScreen != fullScreen)
            {
                Screen.fullScreen = fullScreen;
            }
        }

        HotkeyHintSettings.ReloadFromPrefs();
        GameFeelAccessibilitySettings.ReloadFromPrefs();
    }

    private void Awake()
    {
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;

        ValidateRequiredReferences();
        BindListeners();
        BindRelicFilterSortListeners();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        TooltipManager.OnTooltipEnabledChanged -= HandleTooltipEnabledChanged;
        TooltipManager.OnTooltipEnabledChanged += HandleTooltipEnabledChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleHotkeyHintSettingChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged += HandleHotkeyHintSettingChanged;
        GameFeelAccessibilitySettings.OnShakeStrengthChanged -= HandleShakeStrengthSettingChanged;
        GameFeelAccessibilitySettings.OnShakeStrengthChanged += HandleShakeStrengthSettingChanged;
        GameFeelAccessibilitySettings.OnReduceFlashingChanged -= HandleReduceFlashingSettingChanged;
        GameFeelAccessibilitySettings.OnReduceFlashingChanged += HandleReduceFlashingSettingChanged;
        GameFeelAccessibilitySettings.OnReduceCameraMotionChanged -= HandleReduceCameraMotionSettingChanged;
        GameFeelAccessibilitySettings.OnReduceCameraMotionChanged += HandleReduceCameraMotionSettingChanged;
        GameSceneManager.OnSceneLocationChanged -= HandleSceneLocationChanged;
        GameSceneManager.OnSceneLocationChanged += HandleSceneLocationChanged;
        SyncTooltipSettingUI(TooltipManager.IsTooltipEnabled);
        SyncHotkeyHintSettingUI(HotkeyHintSettings.ShowHotkeyHints);
        SyncAccessibilitySettingsUI();
        RefreshAbandonRunButtonVisibility();
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        TooltipManager.OnTooltipEnabledChanged -= HandleTooltipEnabledChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleHotkeyHintSettingChanged;
        GameFeelAccessibilitySettings.OnShakeStrengthChanged -= HandleShakeStrengthSettingChanged;
        GameFeelAccessibilitySettings.OnReduceFlashingChanged -= HandleReduceFlashingSettingChanged;
        GameFeelAccessibilitySettings.OnReduceCameraMotionChanged -= HandleReduceCameraMotionSettingChanged;
        GameSceneManager.OnSceneLocationChanged -= HandleSceneLocationChanged;
        // 비정상 비활성화·씬 언로드 시에도 게임 시간이 0에 고착되지 않도록 복원합니다.
        RestoreGameTime(forceFallbackIfZero: false);
    }

    private void OnDestroy()
    {
        RestoreGameTime(forceFallbackIfZero: false);
        TooltipManager.OnTooltipEnabledChanged -= HandleTooltipEnabledChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleHotkeyHintSettingChanged;
        GameFeelAccessibilitySettings.OnShakeStrengthChanged -= HandleShakeStrengthSettingChanged;
        GameFeelAccessibilitySettings.OnReduceFlashingChanged -= HandleReduceFlashingSettingChanged;
        GameFeelAccessibilitySettings.OnReduceCameraMotionChanged -= HandleReduceCameraMotionSettingChanged;
        GameSceneManager.OnSceneLocationChanged -= HandleSceneLocationChanged;
        UnbindListeners();
        UnbindRelicFilterSortListeners();
        ClearSpawnedRelicRows();
        _filteredCompendiumRelics.Clear();
    }

    public override void Open()
    {
        if (UIManager.instance != null)
        {
            base.Open();
            return;
        }

        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        OnOpen();
    }

    public override void Close()
    {
        if (UIManager.instance != null)
        {
            base.Close();
            return;
        }

        OnClose();
        gameObject.SetActive(false);
    }

    public override void OnOpen()
    {
        base.OnOpen();
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;
        _isTransitioning = false;
        PauseGameTime();

        ValidateRequiredReferences();
        BindListeners();
        BindRelicFilterSortListeners();

        if (returnToTitleButton != null)
        {
            returnToTitleButton.interactable = true;
        }

        RefreshAbandonRunButtonVisibility();
        ClearStatusMessage();
        RefreshSettingsUI();
        SwitchViewMode(ViewMode.Main);
    }

    public override void OnClose()
    {
        base.OnClose();

        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }

        CloseOpenedDeckPanelIfNeeded();
        ClearStatusMessage();
        SwitchViewMode(ViewMode.Main);
        RestoreGameTime(forceFallbackIfZero: true);
    }

    public override void OnCancelInput()
    {
        if (_currentViewMode != ViewMode.Main)
        {
            OnBackToMainClicked();
            return;
        }

        base.OnCancelInput();
    }

    private void BindListeners()
    {
        if (_listenersBound)
        {
            return;
        }

        if (resumeButton != null) resumeButton.onClick.AddListener(OnResumeClicked);
        if (compendiumButton != null) compendiumButton.onClick.AddListener(OnCompendiumClicked);
        if (relicCompendiumButton != null) relicCompendiumButton.onClick.AddListener(OnRelicCompendiumClicked);
        if (settingsButton != null) settingsButton.onClick.AddListener(OnSettingsClicked);
        if (abandonRunButton != null) abandonRunButton.onClick.AddListener(OnAbandonRunClicked);
        if (returnToTitleButton != null) returnToTitleButton.onClick.AddListener(OnReturnToTitleClicked);
        if (settingsBackButton != null) settingsBackButton.onClick.AddListener(OnBackToMainClicked);
        if (relicBackButton != null) relicBackButton.onClick.AddListener(OnBackToMainClicked);

        if (masterVolumeSlider != null) masterVolumeSlider.onValueChanged.AddListener(OnMasterVolumeChanged);
        if (bgmVolumeSlider != null)
        {
            bgmVolumeSlider.onValueChanged.RemoveListener(OnBgmVolumeChanged);
            bgmVolumeSlider.onValueChanged.AddListener(OnBgmVolumeChanged);
        }
        if (sfxVolumeSlider != null)
        {
            sfxVolumeSlider.onValueChanged.RemoveListener(OnSfxVolumeChanged);
            sfxVolumeSlider.onValueChanged.AddListener(OnSfxVolumeChanged);
        }
        if (fullScreenToggle != null) fullScreenToggle.onValueChanged.AddListener(OnFullScreenToggleChanged);
        if (tooltipToggle != null)
        {
            tooltipToggle.onValueChanged.RemoveListener(OnTooltipToggleChanged);
            tooltipToggle.onValueChanged.AddListener(OnTooltipToggleChanged);
        }
        if (hotkeyHintToggle != null)
        {
            hotkeyHintToggle.onValueChanged.RemoveListener(OnHotkeyHintToggleChanged);
            hotkeyHintToggle.onValueChanged.AddListener(OnHotkeyHintToggleChanged);
        }
        if (shakeStrengthSlider != null)
        {
            shakeStrengthSlider.onValueChanged.RemoveListener(OnShakeStrengthChanged);
            shakeStrengthSlider.onValueChanged.AddListener(OnShakeStrengthChanged);
        }
        if (reduceFlashingToggle != null)
        {
            reduceFlashingToggle.onValueChanged.RemoveListener(OnReduceFlashingToggleChanged);
            reduceFlashingToggle.onValueChanged.AddListener(OnReduceFlashingToggleChanged);
        }
        if (reduceCameraMotionToggle != null)
        {
            reduceCameraMotionToggle.onValueChanged.RemoveListener(OnReduceCameraMotionToggleChanged);
            reduceCameraMotionToggle.onValueChanged.AddListener(OnReduceCameraMotionToggleChanged);
        }

        _listenersBound = true;
    }

    private void UnbindListeners()
    {
        if (!_listenersBound)
        {
            return;
        }

        if (resumeButton != null) resumeButton.onClick.RemoveListener(OnResumeClicked);
        if (compendiumButton != null) compendiumButton.onClick.RemoveListener(OnCompendiumClicked);
        if (relicCompendiumButton != null) relicCompendiumButton.onClick.RemoveListener(OnRelicCompendiumClicked);
        if (settingsButton != null) settingsButton.onClick.RemoveListener(OnSettingsClicked);
        if (abandonRunButton != null) abandonRunButton.onClick.RemoveListener(OnAbandonRunClicked);
        if (returnToTitleButton != null) returnToTitleButton.onClick.RemoveListener(OnReturnToTitleClicked);
        if (settingsBackButton != null) settingsBackButton.onClick.RemoveListener(OnBackToMainClicked);
        if (relicBackButton != null) relicBackButton.onClick.RemoveListener(OnBackToMainClicked);

        if (masterVolumeSlider != null) masterVolumeSlider.onValueChanged.RemoveListener(OnMasterVolumeChanged);
        if (bgmVolumeSlider != null) bgmVolumeSlider.onValueChanged.RemoveListener(OnBgmVolumeChanged);
        if (sfxVolumeSlider != null) sfxVolumeSlider.onValueChanged.RemoveListener(OnSfxVolumeChanged);
        if (fullScreenToggle != null) fullScreenToggle.onValueChanged.RemoveListener(OnFullScreenToggleChanged);
        if (tooltipToggle != null) tooltipToggle.onValueChanged.RemoveListener(OnTooltipToggleChanged);
        if (hotkeyHintToggle != null) hotkeyHintToggle.onValueChanged.RemoveListener(OnHotkeyHintToggleChanged);
        if (shakeStrengthSlider != null) shakeStrengthSlider.onValueChanged.RemoveListener(OnShakeStrengthChanged);
        if (reduceFlashingToggle != null) reduceFlashingToggle.onValueChanged.RemoveListener(OnReduceFlashingToggleChanged);
        if (reduceCameraMotionToggle != null) reduceCameraMotionToggle.onValueChanged.RemoveListener(OnReduceCameraMotionToggleChanged);

        _listenersBound = false;
    }

    private void SwitchViewMode(ViewMode mode)
    {
        _currentViewMode = mode;
        if (mainMenuGroup != null) mainMenuGroup.SetActive(mode == ViewMode.Main);
        if (settingsGroup != null) settingsGroup.SetActive(mode == ViewMode.Settings);
        if (relicCompendiumGroup != null) relicCompendiumGroup.SetActive(mode == ViewMode.RelicCompendium);

        if (mode == ViewMode.Main)
        {
            RefreshAbandonRunButtonVisibility();
        }

        if (windowFrameRect != null)
        {
            switch (mode)
            {
                case ViewMode.Settings:
                    ApplyClampedWindowSize(settingsWindowSize);
                    break;
                case ViewMode.RelicCompendium:
                    ApplyClampedWindowSize(relicCompendiumWindowSize);
                    break;
                default:
                    ApplyClampedWindowSize(IsInActiveDungeonRun() ? inDungeonWindowSize : defaultWindowSize);
                    break;
            }
        }

        if (titleText != null)
        {
            switch (mode)
            {
                case ViewMode.Settings:
                    titleText.text = "게임 설정";
                    break;
                case ViewMode.RelicCompendium:
                    titleText.text = "유물 도감";
                    break;
                default:
                    titleText.text = "일시정지 메뉴";
                    break;
            }
        }
    }

    private void OnResumeClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Close();
    }

    private void OnCompendiumClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        ClearStatusMessage();

        if (UIManager.instance == null)
        {
            ShowStatusMessage("UIManager를 찾을 수 없어 도감을 열 수 없습니다.");
            return;
        }

        bool hasDeckPanel = UIManager.instance.GetUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK) != null ||
                            (AssetCacheManager.instance != null &&
                             AssetCacheManager.instance.TryGetUI(UIConstants.PANEL_CARD_DECK, out _));

        if (!hasDeckPanel)
        {
            ShowStatusMessage("카드 도감 UI 프리팹이 등록되지 않았습니다.");
            return;
        }

        IReadOnlyList<Card> compendiumCards = CompendiumCatalogService.GetCards();
        if (compendiumCards.Count == 0)
        {
            ShowStatusMessage("표시할 카드 도감 데이터가 없습니다.");
            return;
        }

        CardDeckViewPanel deckPanel = UIManager.instance.OpenUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, false);
        if (deckPanel == null)
        {
            ShowStatusMessage("카드 도감 패널을 열 수 없습니다.");
            return;
        }

        _openedDeckPanel = deckPanel;
        deckPanel.uiLayerType = UILayerType.Popup;
        UIManager.instance.PushActiveUIPanel(deckPanel);

        deckPanel.OpenCompendium("카드 도감", compendiumCards, onCancel: RestoreOpenedDeckPanelIfClosed);
    }

    private void OnRelicCompendiumClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        ClearStatusMessage();
        ResetRelicFilterAndSortState();
        BindRelicFilterSortListeners();
        EnsureRelicCompendiumBuilt();
        UpdateRelicFilterSortControlBarUI();
        SwitchViewMode(ViewMode.RelicCompendium);
    }

    private void OnSettingsClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        ClearStatusMessage();
        RefreshSettingsUI();
        SwitchViewMode(ViewMode.Settings);
    }

    private void OnBackToMainClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        ClearStatusMessage();
        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }
        SwitchViewMode(ViewMode.Main);
    }

    private static bool IsInActiveDungeonRun()
    {
        return GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon;
    }

    private void HandleSceneLocationChanged()
    {
        RefreshAbandonRunButtonVisibility();
        if (mainMenuGroup != null && mainMenuGroup.activeSelf && windowFrameRect != null)
        {
            ApplyClampedWindowSize(IsInActiveDungeonRun() ? inDungeonWindowSize : defaultWindowSize);
        }
    }

    private void OnRectTransformDimensionsChange()
    {
        if (windowFrameRect != null && _currentDesiredWindowSize.x > 0f && _currentDesiredWindowSize.y > 0f)
        {
            ApplyClampedWindowSize(_currentDesiredWindowSize);
        }
    }

    /// <summary>
    /// 720p·16:10·21:9 등 어떤 해상도에서도 일시정지 창이 부모 안전 영역 밖으로 클리핑되지 않도록 크기를 클램핑합니다.
    /// </summary>
    private void ApplyClampedWindowSize(Vector2 desiredSize)
    {
        _currentDesiredWindowSize = desiredSize;
        if (windowFrameRect == null)
        {
            return;
        }

        RectTransform parentRect = windowFrameRect.parent as RectTransform;
        if (parentRect != null)
        {
            Vector2 available = parentRect.rect.size;
            if (available.x > 0f && available.y > 0f)
            {
                const float margin = 48f;
                float maxWidth = Mathf.Max(240f, available.x - margin);
                float maxHeight = Mathf.Max(240f, available.y - margin);
                windowFrameRect.sizeDelta = new Vector2(
                    Mathf.Min(desiredSize.x, maxWidth),
                    Mathf.Min(desiredSize.y, maxHeight));
                return;
            }
        }

        windowFrameRect.sizeDelta = desiredSize;
    }

    private void RefreshAbandonRunButtonVisibility()
    {
        if (abandonRunButton == null)
        {
            return;
        }

        bool isInDungeon = IsInActiveDungeonRun();
        abandonRunButton.gameObject.SetActive(isInDungeon);
        abandonRunButton.interactable = isInDungeon && !_isTransitioning;
    }

    private void OnAbandonRunClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        if (_isTransitioning || !IsInActiveDungeonRun())
        {
            return;
        }

        ClearStatusMessage();

        if (UIManager.instance == null)
        {
            ShowStatusMessage("확인 팝업을 열 수 없어 런을 포기할 수 없습니다.");
            return;
        }

        UIManager.instance.ShowConfirmDialog(
            "이번 런 포기",
            "현재 진행 중인 던전 런을 포기하고 은신처로 귀환하시겠습니까?\n이번 런에서 획득한 카드·유물·골드는 초기화되며, 영구 성장 요소는 보존됩니다.",
            onConfirm: ExecuteAbandonRun,
            onCancel: null,
            confirmLabel: "런 포기",
            cancelLabel: "취소");
    }

    private void ExecuteAbandonRun()
    {
        if (_isTransitioning || !IsInActiveDungeonRun())
        {
            return;
        }

        _isTransitioning = true;
        if (abandonRunButton != null)
        {
            abandonRunButton.interactable = false;
        }
        if (returnToTitleButton != null)
        {
            returnToTitleButton.interactable = false;
        }

        // 1. 시간 배율 전체 초기화 및 팝업 닫기 (히트스톱 중 런 포기 시 0.05f 고착 방지)
        _isTimePaused = false;
        TimeScaleCoordinator.ResetAll();
        CloseOpenedDeckPanelIfNeeded();
        Close();
        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.AbandonRunToHideout();
        }
    }

    private void OnReturnToTitleClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        if (_isTransitioning)
        {
            return;
        }

        _isTransitioning = true;
        if (returnToTitleButton != null)
        {
            returnToTitleButton.interactable = false;
        }

        // 1. 시간 배율 전체 초기화 및 팝업 닫기 (히트스톱 중 타이틀 복귀 시 0.05f 고착 방지)
        _isTimePaused = false;
        TimeScaleCoordinator.ResetAll();
        CloseOpenedDeckPanelIfNeeded();
        Close();
        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.SaveAndReturnToTitle();
        }
        else if (SceneLoadManager.instance != null)
        {
            SceneLoadManager.instance.LoadScene("MainMenu");
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }
    }

    private void RefreshSettingsUI()
    {
        _isSyncingSettingsUI = true;

        float savedMaster = PlayerPrefs.HasKey(PREF_MASTER_VOLUME)
            ? Mathf.Clamp01(PlayerPrefs.GetFloat(PREF_MASTER_VOLUME, 1f))
            : AudioManager.SavedMasterVolume;

        AudioManager.SetMasterVolume(savedMaster, savePrefs: false);

        if (masterVolumeSlider != null)
        {
            masterVolumeSlider.minValue = 0f;
            masterVolumeSlider.maxValue = 1f;
            masterVolumeSlider.SetValueWithoutNotify(savedMaster);
        }
        UpdateMasterVolumeText(savedMaster);

        float savedBgm = AudioManager.SavedBgmVolume;
        if (bgmVolumeSlider != null)
        {
            bgmVolumeSlider.minValue = 0f;
            bgmVolumeSlider.maxValue = 1f;
            bgmVolumeSlider.SetValueWithoutNotify(savedBgm);
        }
        UpdateBgmVolumeText(savedBgm);

        float savedSfx = AudioManager.SavedSfxVolume;
        if (sfxVolumeSlider != null)
        {
            sfxVolumeSlider.minValue = 0f;
            sfxVolumeSlider.maxValue = 1f;
            sfxVolumeSlider.SetValueWithoutNotify(savedSfx);
        }
        UpdateSfxVolumeText(savedSfx);

        bool isFullScreen = PlayerPrefs.HasKey(PREF_FULLSCREEN)
            ? PlayerPrefs.GetInt(PREF_FULLSCREEN, Screen.fullScreen ? 1 : 0) == 1
            : Screen.fullScreen;

        if (fullScreenToggle != null)
        {
            fullScreenToggle.SetIsOnWithoutNotify(isFullScreen);
        }

        UpdateFullScreenStatusText(isFullScreen);

        bool isTooltipEnabled = TooltipManager.IsTooltipEnabled;
        if (tooltipToggle != null)
        {
            tooltipToggle.SetIsOnWithoutNotify(isTooltipEnabled);
        }

        UpdateTooltipStatusText(isTooltipEnabled);

        bool showHotkeyHints = HotkeyHintSettings.ShowHotkeyHints;
        if (hotkeyHintToggle != null)
        {
            hotkeyHintToggle.SetIsOnWithoutNotify(showHotkeyHints);
        }

        UpdateHotkeyHintStatusText(showHotkeyHints);
        RefreshAccessibilitySettingLabels();
        SyncAccessibilitySettingsUI();
        _isSyncingSettingsUI = false;
    }

    private void OnMasterVolumeChanged(float value)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        float clamped = Mathf.Clamp01(value);
        AudioManager.SetMasterVolume(clamped, savePrefs: true);
        UpdateMasterVolumeText(clamped);
    }

    private void OnBgmVolumeChanged(float value)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        float clamped = Mathf.Clamp01(value);
        AudioManager.SetBgmVolume(clamped, savePrefs: true);
        UpdateBgmVolumeText(clamped);
    }

    private void OnSfxVolumeChanged(float value)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        float clamped = Mathf.Clamp01(value);
        AudioManager.SetSfxVolume(clamped, savePrefs: true);
        UpdateSfxVolumeText(clamped);
    }

    private void OnFullScreenToggleChanged(bool isFullScreen)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        Screen.fullScreen = isFullScreen;
        PlayerPrefs.SetInt(PREF_FULLSCREEN, isFullScreen ? 1 : 0);
        PlayerPrefs.Save();

        UpdateFullScreenStatusText(isFullScreen);
    }

    private void OnTooltipToggleChanged(bool isEnabled)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        TooltipManager.SetTooltipEnabled(isEnabled);
        UpdateTooltipStatusText(isEnabled);
    }

    private void HandleTooltipEnabledChanged(bool isEnabled)
    {
        SyncTooltipSettingUI(isEnabled);
    }

    private void SyncTooltipSettingUI(bool isEnabled)
    {
        bool prevSync = _isSyncingSettingsUI;
        _isSyncingSettingsUI = true;
        try
        {
            if (tooltipToggle != null)
            {
                tooltipToggle.SetIsOnWithoutNotify(isEnabled);
            }
            UpdateTooltipStatusText(isEnabled);
        }
        finally
        {
            _isSyncingSettingsUI = prevSync;
        }
    }

    private void OnHotkeyHintToggleChanged(bool isEnabled)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        HotkeyHintSettings.SetShowHotkeyHints(isEnabled, savePrefs: true);
        UpdateHotkeyHintStatusText(isEnabled);
    }

    private void HandleHotkeyHintSettingChanged(bool isEnabled)
    {
        SyncHotkeyHintSettingUI(isEnabled);
    }

    private void SyncHotkeyHintSettingUI(bool isEnabled)
    {
        bool prevSync = _isSyncingSettingsUI;
        _isSyncingSettingsUI = true;
        try
        {
            if (hotkeyHintToggle != null)
            {
                hotkeyHintToggle.SetIsOnWithoutNotify(isEnabled);
            }
            UpdateHotkeyHintStatusText(isEnabled);
        }
        finally
        {
            _isSyncingSettingsUI = prevSync;
        }
    }

    private void UpdateMasterVolumeText(float volume)
    {
        if (masterVolumeValueText != null)
        {
            int percent = Mathf.RoundToInt(Mathf.Clamp01(volume) * 100f);
            masterVolumeValueText.text = $"{percent}%";
        }
    }

    private void UpdateBgmVolumeText(float volume)
    {
        if (bgmVolumeValueText != null)
        {
            int percent = Mathf.RoundToInt(Mathf.Clamp01(volume) * 100f);
            bgmVolumeValueText.text = $"{percent}%";
        }
    }

    private void UpdateSfxVolumeText(float volume)
    {
        if (sfxVolumeValueText != null)
        {
            int percent = Mathf.RoundToInt(Mathf.Clamp01(volume) * 100f);
            sfxVolumeValueText.text = $"{percent}%";
        }
    }

    private void UpdateFullScreenStatusText(bool isFullScreen)
    {
        if (fullScreenStatusText != null)
        {
            fullScreenStatusText.text = isFullScreen ? "전체화면" : "창모드";
        }
    }

    private void UpdateTooltipStatusText(bool isEnabled)
    {
        if (tooltipStatusText != null)
        {
            tooltipStatusText.text = isEnabled ? "ON" : "OFF";
        }
    }

    private void UpdateHotkeyHintStatusText(bool isEnabled)
    {
        if (hotkeyHintStatusText != null)
        {
            hotkeyHintStatusText.text = isEnabled ? "ON" : "OFF";
        }
    }

    private void OnShakeStrengthChanged(float value)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        float clamped = Mathf.Clamp01(value);
        GameFeelAccessibilitySettings.SetShakeStrength(clamped, savePrefs: true);
        UpdateShakeStrengthText(clamped);
    }

    private void OnReduceFlashingToggleChanged(bool isEnabled)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        GameFeelAccessibilitySettings.SetReduceFlashing(isEnabled, savePrefs: true);
        UpdateReduceFlashingStatusText(isEnabled);
    }

    private void OnReduceCameraMotionToggleChanged(bool isEnabled)
    {
        if (_isSyncingSettingsUI)
        {
            return;
        }

        GameFeelAccessibilitySettings.SetReduceCameraMotion(isEnabled, savePrefs: true);
        UpdateReduceCameraMotionStatusText(isEnabled);
    }

    private void HandleShakeStrengthSettingChanged(float strength)
    {
        bool prevSync = _isSyncingSettingsUI;
        _isSyncingSettingsUI = true;
        try
        {
            if (shakeStrengthSlider != null)
            {
                shakeStrengthSlider.minValue = 0f;
                shakeStrengthSlider.maxValue = 1f;
                shakeStrengthSlider.SetValueWithoutNotify(strength);
            }
            UpdateShakeStrengthText(strength);
        }
        finally
        {
            _isSyncingSettingsUI = prevSync;
        }
    }

    private void HandleReduceFlashingSettingChanged(bool isEnabled)
    {
        bool prevSync = _isSyncingSettingsUI;
        _isSyncingSettingsUI = true;
        try
        {
            if (reduceFlashingToggle != null)
            {
                reduceFlashingToggle.SetIsOnWithoutNotify(isEnabled);
            }
            UpdateReduceFlashingStatusText(isEnabled);
        }
        finally
        {
            _isSyncingSettingsUI = prevSync;
        }
    }

    private void HandleReduceCameraMotionSettingChanged(bool isEnabled)
    {
        bool prevSync = _isSyncingSettingsUI;
        _isSyncingSettingsUI = true;
        try
        {
            if (reduceCameraMotionToggle != null)
            {
                reduceCameraMotionToggle.SetIsOnWithoutNotify(isEnabled);
            }
            UpdateReduceCameraMotionStatusText(isEnabled);
        }
        finally
        {
            _isSyncingSettingsUI = prevSync;
        }
    }

    private void SyncAccessibilitySettingsUI()
    {
        HandleShakeStrengthSettingChanged(GameFeelAccessibilitySettings.ShakeStrength);
        HandleReduceFlashingSettingChanged(GameFeelAccessibilitySettings.ReduceFlashing);
        HandleReduceCameraMotionSettingChanged(GameFeelAccessibilitySettings.ReduceCameraMotion);
    }

    private void RefreshAccessibilitySettingLabels()
    {
        if (shakeStrengthLabelText != null)
        {
            shakeStrengthLabelText.text = LocalizationManager.GetOrDefault("settings.shakeStrength", "화면 흔들림");
        }
        if (reduceFlashingLabelText != null)
        {
            reduceFlashingLabelText.text = LocalizationManager.GetOrDefault("settings.reduceFlashing", "플래시 감소");
        }
        if (reduceCameraMotionLabelText != null)
        {
            reduceCameraMotionLabelText.text = LocalizationManager.GetOrDefault("settings.reduceCameraMotion", "카메라 모션 감소");
        }
    }

    private void UpdateShakeStrengthText(float strength)
    {
        if (shakeStrengthValueText != null)
        {
            int percent = Mathf.RoundToInt(Mathf.Clamp01(strength) * 100f);
            shakeStrengthValueText.text = $"{percent}%";
        }
    }

    private void UpdateReduceFlashingStatusText(bool isEnabled)
    {
        if (reduceFlashingStatusText != null)
        {
            reduceFlashingStatusText.text = isEnabled ? "ON" : "OFF";
        }
    }

    private void UpdateReduceCameraMotionStatusText(bool isEnabled)
    {
        if (reduceCameraMotionStatusText != null)
        {
            reduceCameraMotionStatusText.text = isEnabled ? "ON" : "OFF";
        }
    }

    private void PauseGameTime()
    {
        if (!_isTimePaused)
        {
            _isTimePaused = true;
        }

        TimeScaleCoordinator.SetPaused(true);
    }

    private void RestoreGameTime(bool forceFallbackIfZero)
    {
        if (_isTimePaused)
        {
            _isTimePaused = false;
            TimeScaleCoordinator.SetPaused(false);
        }
        else if (forceFallbackIfZero && TimeScaleCoordinator.IsEffectivelyPaused)
        {
            TimeScaleCoordinator.ResetAll();
        }
    }

    private void CloseOpenedDeckPanelIfNeeded()
    {
        if (_openedDeckPanel != null)
        {
            CardDeckViewPanel deckPanel = _openedDeckPanel;
            RestoreOpenedDeckPanelIfClosed();
            if (deckPanel.gameObject.activeSelf)
            {
                deckPanel.Close();
            }
        }
    }

    private void RestoreOpenedDeckPanelIfClosed()
    {
        if (_openedDeckPanel != null)
        {
            _openedDeckPanel = null;
        }
    }

    public void EnsureRelicCompendiumBuilt()
    {
        CompendiumCatalogService.GetRelics();
        RefreshRelicCompendiumList();
    }

    public void CycleRelicRarityFilter()
    {
        _relicRarityFilter = (CompendiumRelicRarityFilter)(((int)_relicRarityFilter + 1) % 7);
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    public void CycleRelicObtainSourceFilter()
    {
        _relicObtainSourceFilter = (CompendiumRelicObtainSourceFilter)(((int)_relicObtainSourceFilter + 1) % 5);
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    public void CycleRelicSortCriteria()
    {
        _relicSortCriteria = (CompendiumRelicSortCriteria)(((int)_relicSortCriteria + 1) % 2);
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    public void ToggleRelicSortDirection()
    {
        _isRelicSortAscending = !_isRelicSortAscending;
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    private void RefreshRelicCompendiumList()
    {
        ClearSpawnedRelicRows();

        IReadOnlyList<RelicData> allRelics = CompendiumCatalogService.GetRelics();
        CompendiumCatalogService.FilterAndSortRelicsInto(
            allRelics,
            _filteredCompendiumRelics,
            _relicRarityFilter,
            _relicObtainSourceFilter,
            _relicSortCriteria,
            _isRelicSortAscending);

        if (relicCountText != null)
        {
            relicCountText.text = $"표시 중인 유물: {_filteredCompendiumRelics.Count} / 전체 {allRelics.Count}종";
        }

        if (relicListContent == null)
        {
            return;
        }

        if (relicRowPrefab == null)
        {
            Debug.LogError("[PauseMenuPanel] relicRowPrefab이 할당되지 않았습니다. PauseMenuPanel.prefab을 확인하세요.", this);
            return;
        }

        for (int i = 0; i < _filteredCompendiumRelics.Count; i++)
        {
            RelicCompendiumItemUI rowItem = Instantiate(relicRowPrefab, relicListContent, false);
            if (rowItem != null)
            {
                rowItem.Setup(_filteredCompendiumRelics[i]);
                _spawnedRelicRows.Add(rowItem.gameObject);
            }
        }
    }

    private void ClearSpawnedRelicRows()
    {
        for (int i = 0; i < _spawnedRelicRows.Count; i++)
        {
            if (_spawnedRelicRows[i] != null)
            {
                DestroyOrImmediate(_spawnedRelicRows[i]);
            }
        }
        _spawnedRelicRows.Clear();
    }

    private void ResetRelicFilterAndSortState()
    {
        _relicRarityFilter = CompendiumRelicRarityFilter.All;
        _relicObtainSourceFilter = CompendiumRelicObtainSourceFilter.All;
        _relicSortCriteria = CompendiumRelicSortCriteria.Rarity;
        _isRelicSortAscending = true;
    }

    private void BindRelicFilterSortListeners()
    {
        if (_relicFilterListenersBound) return;

        if (relicRarityFilterButton != null) relicRarityFilterButton.onClick.AddListener(CycleRelicRarityFilter);
        if (relicObtainSourceFilterButton != null) relicObtainSourceFilterButton.onClick.AddListener(CycleRelicObtainSourceFilter);
        if (relicSortCriteriaButton != null) relicSortCriteriaButton.onClick.AddListener(CycleRelicSortCriteria);
        if (relicSortDirectionButton != null) relicSortDirectionButton.onClick.AddListener(ToggleRelicSortDirection);

        _relicFilterListenersBound = true;
    }

    private void UnbindRelicFilterSortListeners()
    {
        if (!_relicFilterListenersBound) return;

        if (relicRarityFilterButton != null) relicRarityFilterButton.onClick.RemoveListener(CycleRelicRarityFilter);
        if (relicObtainSourceFilterButton != null) relicObtainSourceFilterButton.onClick.RemoveListener(CycleRelicObtainSourceFilter);
        if (relicSortCriteriaButton != null) relicSortCriteriaButton.onClick.RemoveListener(CycleRelicSortCriteria);
        if (relicSortDirectionButton != null) relicSortDirectionButton.onClick.RemoveListener(ToggleRelicSortDirection);

        _relicFilterListenersBound = false;
    }

    private void UpdateRelicFilterSortControlBarUI()
    {
        if (relicRarityFilterText != null) relicRarityFilterText.text = CompendiumCatalogService.GetRelicRarityFilterLabel(_relicRarityFilter);
        if (relicObtainSourceFilterText != null) relicObtainSourceFilterText.text = CompendiumCatalogService.GetRelicObtainSourceFilterLabel(_relicObtainSourceFilter);
        if (relicSortCriteriaText != null) relicSortCriteriaText.text = CompendiumCatalogService.GetRelicSortCriteriaLabel(_relicSortCriteria);
        if (relicSortDirectionText != null) relicSortDirectionText.text = _isRelicSortAscending ? "▲ 오름차순" : "▼ 내림차순";
    }

    private static void DestroyOrImmediate(GameObject target)
    {
        if (target == null) return;
        if (Application.isPlaying)
        {
            Destroy(target);
        }
        else
        {
            DestroyImmediate(target);
        }
    }

    private void ShowStatusMessage(string message)
    {
        if (statusMessageText != null)
        {
            statusMessageText.text = message;
            statusMessageText.gameObject.SetActive(!string.IsNullOrEmpty(message));
        }
        else
        {
            Debug.LogWarning($"[PauseMenuPanel] {message}");
        }
    }

    private void ClearStatusMessage()
    {
        if (statusMessageText != null)
        {
            statusMessageText.text = string.Empty;
            statusMessageText.gameObject.SetActive(false);
        }
    }

    private void ValidateRequiredReferences()
    {
        if (windowFrameRect == null || mainMenuGroup == null || settingsGroup == null || relicCompendiumGroup == null)
        {
            Debug.LogError("[PauseMenuPanel] 필수 레이아웃 컨테이너 참조가 누락되었습니다. PauseMenuPanel.prefab 직렬화 슬롯을 확인하세요.", this);
        }

        if (abandonRunButton == null)
        {
            Debug.LogError("[PauseMenuPanel] abandonRunButton 참조가 누락되었습니다. PauseMenuPanel.prefab 직렬화 슬롯을 확인하세요.", this);
        }

        if (masterVolumeSlider == null || bgmVolumeSlider == null || sfxVolumeSlider == null ||
            fullScreenToggle == null || tooltipToggle == null || hotkeyHintToggle == null ||
            shakeStrengthSlider == null || reduceFlashingToggle == null || reduceCameraMotionToggle == null)
        {
            Debug.LogError("[PauseMenuPanel] 필수 설정 컨트롤 참조가 누락되었습니다. PauseMenuPanel.prefab 직렬화 슬롯을 확인하세요.", this);
        }

        if (relicFilterSortBarRoot == null || relicRarityFilterButton == null || relicObtainSourceFilterButton == null ||
            relicSortCriteriaButton == null || relicSortDirectionButton == null || relicRowPrefab == null)
        {
            Debug.LogError("[PauseMenuPanel] 유물 도감 필터/정렬 또는 항목 프리팹 참조가 누락되었습니다. PauseMenuPanel.prefab 직렬화 슬롯을 확인하세요.", this);
        }
    }
}
