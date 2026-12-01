using GameItem.Types;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using XLua;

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

    public enum RelicRarityFilter
    {
        All = 0,
        Common = 1,
        Rare = 2,
        Unique = 3,
        Boss = 4
    }

    public enum RelicObtainSourceFilter
    {
        All = 0,
        Standard = 1,
        BossOnly = 2,
        EventOnly = 3
    }

    public enum RelicSortCriteria
    {
        Rarity = 0,
        Name = 1
    }

    [Header("Window Layout")]
    [SerializeField] private RectTransform windowFrameRect;
    [SerializeField] private Vector2 defaultWindowSize = new Vector2(460f, 520f);
    [SerializeField] private Vector2 settingsWindowSize = new Vector2(460f, 700f);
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

    private readonly List<Card> _cachedCompendiumCards = new List<Card>();
    private readonly List<RelicData> _allCompendiumRelics = new List<RelicData>();
    private readonly List<RelicData> _filteredCompendiumRelics = new List<RelicData>();
    private readonly List<GameObject> _spawnedRelicRows = new List<GameObject>();

    private CardDeckViewPanel _openedDeckPanel;
    private bool _listenersBound;
    private bool _relicFilterListenersBound;
    private bool _isTransitioning;
    private bool _isSyncingSettingsUI;
    private bool _relicListBuilt;
    private bool _isTimePaused;
    private float _timeScaleBeforePause = 1f;

    private RelicRarityFilter _relicRarityFilter = RelicRarityFilter.All;
    private RelicObtainSourceFilter _relicObtainSourceFilter = RelicObtainSourceFilter.All;
    private RelicSortCriteria _relicSortCriteria = RelicSortCriteria.Rarity;
    private bool _isRelicSortAscending = true;

    public RelicRarityFilter CurrentRelicRarityFilter => _relicRarityFilter;
    public RelicObtainSourceFilter CurrentRelicObtainSourceFilter => _relicObtainSourceFilter;
    public RelicSortCriteria CurrentRelicSortCriteria => _relicSortCriteria;
    public bool IsRelicSortAscending => _isRelicSortAscending;
    public int TotalCompendiumRelicCount => _allCompendiumRelics.Count;
    public int DisplayedRelicCount => _filteredCompendiumRelics.Count;
    public IReadOnlyList<RelicData> CurrentDisplayedRelics => _filteredCompendiumRelics;
    public IReadOnlyList<Card> CachedCompendiumCards => _cachedCompendiumCards;

    public override bool CanCloseByCancel => true;
    public override bool DestroyOnClose => false;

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
    }

    private void Awake()
    {
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;

        ValidateRequiredReferences();
        BindListeners();
        BindRelicFilterSortListeners();
        LuaManager.OnBeforeLuaEnvDispose -= DisposeCompendiumCards;
        LuaManager.OnBeforeLuaEnvDispose += DisposeCompendiumCards;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        TooltipManager.OnTooltipEnabledChanged -= HandleTooltipEnabledChanged;
        TooltipManager.OnTooltipEnabledChanged += HandleTooltipEnabledChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleHotkeyHintSettingChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged += HandleHotkeyHintSettingChanged;
        SyncTooltipSettingUI(TooltipManager.IsTooltipEnabled);
        SyncHotkeyHintSettingUI(HotkeyHintSettings.ShowHotkeyHints);
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        TooltipManager.OnTooltipEnabledChanged -= HandleTooltipEnabledChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleHotkeyHintSettingChanged;
        // 비정상 비활성화·씬 언로드 시에도 게임 시간이 0에 고착되지 않도록 복원합니다.
        RestoreGameTime(forceFallbackIfZero: false);
    }

    private void OnDestroy()
    {
        RestoreGameTime(forceFallbackIfZero: false);
        LuaManager.OnBeforeLuaEnvDispose -= DisposeCompendiumCards;
        TooltipManager.OnTooltipEnabledChanged -= HandleTooltipEnabledChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleHotkeyHintSettingChanged;
        UnbindListeners();
        UnbindRelicFilterSortListeners();
        DisposeCompendiumCards();
        ClearSpawnedRelicRows();
        _allCompendiumRelics.Clear();
        _filteredCompendiumRelics.Clear();
        _relicListBuilt = false;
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
        if (returnToTitleButton != null) returnToTitleButton.onClick.RemoveListener(OnReturnToTitleClicked);
        if (settingsBackButton != null) settingsBackButton.onClick.RemoveListener(OnBackToMainClicked);
        if (relicBackButton != null) relicBackButton.onClick.RemoveListener(OnBackToMainClicked);

        if (masterVolumeSlider != null) masterVolumeSlider.onValueChanged.RemoveListener(OnMasterVolumeChanged);
        if (bgmVolumeSlider != null) bgmVolumeSlider.onValueChanged.RemoveListener(OnBgmVolumeChanged);
        if (sfxVolumeSlider != null) sfxVolumeSlider.onValueChanged.RemoveListener(OnSfxVolumeChanged);
        if (fullScreenToggle != null) fullScreenToggle.onValueChanged.RemoveListener(OnFullScreenToggleChanged);
        if (tooltipToggle != null) tooltipToggle.onValueChanged.RemoveListener(OnTooltipToggleChanged);
        if (hotkeyHintToggle != null) hotkeyHintToggle.onValueChanged.RemoveListener(OnHotkeyHintToggleChanged);

        _listenersBound = false;
    }

    private void SwitchViewMode(ViewMode mode)
    {
        if (mainMenuGroup != null) mainMenuGroup.SetActive(mode == ViewMode.Main);
        if (settingsGroup != null) settingsGroup.SetActive(mode == ViewMode.Settings);
        if (relicCompendiumGroup != null) relicCompendiumGroup.SetActive(mode == ViewMode.RelicCompendium);

        if (windowFrameRect != null)
        {
            switch (mode)
            {
                case ViewMode.Settings:
                    windowFrameRect.sizeDelta = settingsWindowSize;
                    break;
                case ViewMode.RelicCompendium:
                    windowFrameRect.sizeDelta = relicCompendiumWindowSize;
                    break;
                default:
                    windowFrameRect.sizeDelta = defaultWindowSize;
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

        EnsureCompendiumCardsBuilt();
        if (_cachedCompendiumCards.Count == 0)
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

        if (!deckPanel.gameObject.activeSelf)
        {
            UIManager.instance.PushActiveUIPanel(deckPanel);
        }

        deckPanel.OpenCompendium("카드 도감", _cachedCompendiumCards, onCancel: RestoreOpenedDeckPanelIfClosed);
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

        // 1. 진행 상황 안전 저장 (사망 직후 상태는 덮어쓰지 않음)
        if (GameSceneManager.instance != null)
        {
            bool isPlayerDead = GameSceneManager.instance.player != null &&
                                GameSceneManager.instance.player.character != null &&
                                GameSceneManager.instance.player.character.isDead;

            if (!isPlayerDead)
            {
                int saveSlot = GameSceneManager.instance.currentSaveSlot;
                RunManager activeRun = GameSceneManager.instance.isInDungeon ? RunManager.instance : null;
                SaveSystem.SaveGame(activeRun, saveSlot);
            }
        }

        // 2. 시간 배율 복원 및 팝업 닫기
        RestoreGameTime(forceFallbackIfZero: true);
        CloseOpenedDeckPanelIfNeeded();
        Close();

        // 3. 타이틀 씬(MainMenu)으로 전환 (GameOverPanel.OnReturnToTitleClicked 규약과 동일)
        if (SceneLoadManager.instance != null)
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

    private void PauseGameTime()
    {
        if (!_isTimePaused)
        {
            // 중복 OnOpen 호출 시 0f로 덮어쓰지 않도록 최초 일시정지 진입 시점의 양수 배율만 보존합니다.
            float currentScale = Time.timeScale;
            _timeScaleBeforePause = currentScale > 0f ? currentScale : 1f;
            _isTimePaused = true;
        }

        Time.timeScale = 0f;
    }

    private void RestoreGameTime(bool forceFallbackIfZero)
    {
        if (_isTimePaused)
        {
            _isTimePaused = false;
            Time.timeScale = _timeScaleBeforePause > 0f ? _timeScaleBeforePause : 1f;
            _timeScaleBeforePause = 1f;
        }
        else if (forceFallbackIfZero && Time.timeScale <= 0f)
        {
            Time.timeScale = 1f;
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

    public void EnsureCompendiumCardsBuilt()
    {
        if (_cachedCompendiumCards.Count > 0)
        {
            return;
        }

        if (ModLoader.Instance == null || ModLoader.Instance.CardDatabase == null)
        {
            Debug.LogWarning("[PauseMenuPanel] ModLoader.CardDatabase가 로드되지 않아 카드 도감을 구성할 수 없습니다.");
            return;
        }

        List<CardData> sortedCards = new List<CardData>(ModLoader.Instance.CardDatabase.Count);
        foreach (CardData cardData in ModLoader.Instance.CardDatabase.Values)
        {
            if (cardData != null && cardData.obtainSource != ItemObtainSource.TestOnly)
            {
                sortedCards.Add(cardData);
            }
        }

        sortedCards.Sort(CompareCardDataForCompendium);

        for (int i = 0; i < sortedCards.Count; i++)
        {
            Card tempCard = ModObjectFactory.CreateCard(sortedCards[i], null, -(i + 1));
            if (tempCard != null)
            {
                _cachedCompendiumCards.Add(tempCard);
            }
        }
    }

    private void DisposeCompendiumCards()
    {
        for (int i = 0; i < _cachedCompendiumCards.Count; i++)
        {
            if (_cachedCompendiumCards[i] != null)
            {
                _cachedCompendiumCards[i].Dispose();
            }
        }
        _cachedCompendiumCards.Clear();
    }

    public void EnsureRelicCompendiumBuilt()
    {
        if (!_relicListBuilt)
        {
            _allCompendiumRelics.Clear();

            if (ModLoader.Instance != null && ModLoader.Instance.RelicDatabase != null)
            {
                foreach (RelicData relicData in ModLoader.Instance.RelicDatabase.Values)
                {
                    if (relicData != null && relicData.obtainSource != ItemObtainSource.TestOnly)
                    {
                        _allCompendiumRelics.Add(relicData);
                    }
                }
            }

            _relicListBuilt = true;
        }

        RefreshRelicCompendiumList();
    }

    public void CycleRelicRarityFilter()
    {
        _relicRarityFilter = (RelicRarityFilter)(((int)_relicRarityFilter + 1) % 5);
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    public void CycleRelicObtainSourceFilter()
    {
        _relicObtainSourceFilter = (RelicObtainSourceFilter)(((int)_relicObtainSourceFilter + 1) % 4);
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    public void CycleRelicSortCriteria()
    {
        _relicSortCriteria = (RelicSortCriteria)(((int)_relicSortCriteria + 1) % 2);
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    public void ToggleRelicSortDirection()
    {
        _isRelicSortAscending = !_isRelicSortAscending;
        UpdateRelicFilterSortControlBarUI();
        RefreshRelicCompendiumList();
    }

    /// <summary>
    /// 유물 목록에 도감 필터(TestOnly 기본 제외 + 무기군 필터 포함)와 정렬을 순수하게 적용한 새 리스트를 반환합니다.
    /// </summary>
    public static List<RelicData> FilterAndSortRelics(
        IEnumerable<RelicData> sourceRelics,
        RelicRarityFilter rarityFilter,
        RelicObtainSourceFilter obtainSourceFilter,
        RelicSortCriteria sortCriteria,
        bool isAscending,
        CardDeckViewPanel.ClassFilter classFilter = CardDeckViewPanel.ClassFilter.All)
    {
        List<RelicData> result = new List<RelicData>();
        FilterAndSortRelicsInto(sourceRelics, result, rarityFilter, obtainSourceFilter, sortCriteria, isAscending, classFilter);
        return result;
    }

    /// <summary>
    /// 유물 목록에 도감 필터와 정렬을 적용하여 지정된 출력 리스트에 채웁니다.
    /// </summary>
    public static void FilterAndSortRelicsInto(
        IEnumerable<RelicData> sourceRelics,
        List<RelicData> outputRelics,
        RelicRarityFilter rarityFilter,
        RelicObtainSourceFilter obtainSourceFilter,
        RelicSortCriteria sortCriteria,
        bool isAscending,
        CardDeckViewPanel.ClassFilter classFilter = CardDeckViewPanel.ClassFilter.All)
    {
        if (outputRelics == null) return;
        outputRelics.Clear();

        if (sourceRelics == null) return;

        foreach (RelicData relic in sourceRelics)
        {
            if (MatchesRelicCompendiumFilters(relic, rarityFilter, obtainSourceFilter, classFilter))
            {
                outputRelics.Add(relic);
            }
        }

        outputRelics.Sort((left, right) => CompareRelics(left, right, sortCriteria, isAscending));
    }

    public static bool MatchesRelicCompendiumFilters(
        RelicData relicData,
        RelicRarityFilter rarityFilter,
        RelicObtainSourceFilter obtainSourceFilter,
        CardDeckViewPanel.ClassFilter classFilter = CardDeckViewPanel.ClassFilter.All)
    {
        if (relicData == null) return false;
        if (relicData.obtainSource == ItemObtainSource.TestOnly) return false;

        if (!CardDeckViewPanel.MatchesWeaponClassFilter(relicData.weaponClasses, classFilter))
        {
            return false;
        }

        switch (rarityFilter)
        {
            case RelicRarityFilter.Common:
                if (relicData.rarity != RelicRarity.Common) return false;
                break;
            case RelicRarityFilter.Rare:
                if (relicData.rarity != RelicRarity.Rare) return false;
                break;
            case RelicRarityFilter.Unique:
                if (relicData.rarity != RelicRarity.Unique) return false;
                break;
            case RelicRarityFilter.Boss:
                if (relicData.rarity != RelicRarity.Boss) return false;
                break;
        }

        switch (obtainSourceFilter)
        {
            case RelicObtainSourceFilter.Standard:
                if (relicData.obtainSource != ItemObtainSource.Standard) return false;
                break;
            case RelicObtainSourceFilter.BossOnly:
                if (relicData.obtainSource != ItemObtainSource.BossOnly) return false;
                break;
            case RelicObtainSourceFilter.EventOnly:
                if (relicData.obtainSource != ItemObtainSource.EventOnly) return false;
                break;
        }

        return true;
    }

    public static int CompareRelics(RelicData left, RelicData right, RelicSortCriteria sortCriteria, bool isAscending)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return -1;
        if (right == null) return 1;

        string leftName = !string.IsNullOrEmpty(left.LocalizedName) ? left.LocalizedName : left.relicName;
        string rightName = !string.IsNullOrEmpty(right.LocalizedName) ? right.LocalizedName : right.relicName;

        int primaryCompare;
        if (sortCriteria == RelicSortCriteria.Name)
        {
            primaryCompare = string.Compare(leftName, rightName, StringComparison.Ordinal);
        }
        else
        {
            primaryCompare = left.rarity.CompareTo(right.rarity);
        }

        if (primaryCompare != 0)
        {
            return isAscending ? primaryCompare : -primaryCompare;
        }

        int rarityTie = left.rarity.CompareTo(right.rarity);
        if (rarityTie != 0) return rarityTie;

        int nameTie = string.Compare(leftName, rightName, StringComparison.Ordinal);
        if (nameTie != 0) return nameTie;

        return string.Compare(left.relicName, right.relicName, StringComparison.Ordinal);
    }

    private void RefreshRelicCompendiumList()
    {
        ClearSpawnedRelicRows();

        FilterAndSortRelicsInto(
            _allCompendiumRelics,
            _filteredCompendiumRelics,
            _relicRarityFilter,
            _relicObtainSourceFilter,
            _relicSortCriteria,
            _isRelicSortAscending);

        if (relicCountText != null)
        {
            relicCountText.text = $"표시 중인 유물: {_filteredCompendiumRelics.Count} / 전체 {_allCompendiumRelics.Count}종";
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
        _relicRarityFilter = RelicRarityFilter.All;
        _relicObtainSourceFilter = RelicObtainSourceFilter.All;
        _relicSortCriteria = RelicSortCriteria.Rarity;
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
        if (relicRarityFilterText != null) relicRarityFilterText.text = GetRelicRarityFilterLabel(_relicRarityFilter);
        if (relicObtainSourceFilterText != null) relicObtainSourceFilterText.text = GetRelicObtainSourceFilterLabel(_relicObtainSourceFilter);
        if (relicSortCriteriaText != null) relicSortCriteriaText.text = GetRelicSortCriteriaLabel(_relicSortCriteria);
        if (relicSortDirectionText != null) relicSortDirectionText.text = _isRelicSortAscending ? "▲ 오름차순" : "▼ 내림차순";
    }

    private static string GetRelicRarityFilterLabel(RelicRarityFilter filter)
    {
        switch (filter)
        {
            case RelicRarityFilter.Common: return "등급: Common";
            case RelicRarityFilter.Rare: return "등급: Rare";
            case RelicRarityFilter.Unique: return "등급: Unique";
            case RelicRarityFilter.Boss: return "등급: Boss";
            default: return "등급: 전체";
        }
    }

    private static string GetRelicObtainSourceFilterLabel(RelicObtainSourceFilter filter)
    {
        switch (filter)
        {
            case RelicObtainSourceFilter.Standard: return "획득처: 일반(Standard)";
            case RelicObtainSourceFilter.BossOnly: return "획득처: 보스(BossOnly)";
            case RelicObtainSourceFilter.EventOnly: return "획득처: 이벤트(EventOnly)";
            default: return "획득처: 전체";
        }
    }

    private static string GetRelicSortCriteriaLabel(RelicSortCriteria criteria)
    {
        return criteria == RelicSortCriteria.Name ? "정렬: 이름순" : "정렬: 등급순";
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

    private static int CompareCardDataForCompendium(CardData left, CardData right)
    {
        int rarityCompare = left.rarity.CompareTo(right.rarity);
        if (rarityCompare != 0)
        {
            return rarityCompare;
        }

        int costCompare = left.stamina.CompareTo(right.stamina);
        if (costCompare != 0)
        {
            return costCompare;
        }

        int nameCompare = string.Compare(left.LocalizedName, right.LocalizedName, StringComparison.Ordinal);
        if (nameCompare != 0)
        {
            return nameCompare;
        }

        return string.Compare(left.cardName, right.cardName, StringComparison.Ordinal);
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

        if (masterVolumeSlider == null || bgmVolumeSlider == null || sfxVolumeSlider == null ||
            fullScreenToggle == null || tooltipToggle == null || hotkeyHintToggle == null)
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
