using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 상단 HUD(TopHUDPanel)의 씬 구역별 표시 모드입니다.
/// </summary>
public enum TopHUDDisplayMode
{
    Hideout = 0,
    Dungeon = 1
}

public class TopHUDPanel : UIPanelBase
{
    [Header("Relic UI")]
    [SerializeField] private PlayerRelicUI playerRelicUI;

    public PlayerRelicUI PlayerRelicUI => playerRelicUI;

    [Header("Location Display")]
    [SerializeField] private TextMeshProUGUI locationFloorText;

    [Header("Currency TMP Texts")]
    [SerializeField] private TextMeshProUGUI goldText;
    [SerializeField] private TextMeshProUGUI specialResourceText;

    [Header("Action Buttons")]
    [SerializeField] private Button mapButton;
    [SerializeField] private Button deckButton;
    [SerializeField] private Button pauseMenuButton;

    [Header("Bottom Right Floating Actions")]
    [SerializeField] private RectTransform bottomRightActionGroup;
    [SerializeField] private Button proceedNextButton;
    [SerializeField] private TextMeshProUGUI proceedNextButtonText;

    [Header("Node Reopen Button")]
    [SerializeField] private Button nodeReopenButton;
    [SerializeField] private TextMeshProUGUI nodeReopenButtonText;

    private const string ProceedNextLocalizationKey = "hud.proceedToNextNode";
    private const string ProceedNextDefaultLabel = "다음으로 진행";

    [Header("Battle Speed Toggle")]
    [SerializeField] private Button speedToggleButton;
    [SerializeField] private TextMeshProUGUI speedToggleText;
    [SerializeField] private Image speedToggleBgImage;

    private static readonly Color Speed1xBgColor = new Color(58f / 255f, 63f / 255f, 78f / 255f, 0.98f);
    private static readonly Color Speed1xTextColor = UIStyleTokens.TextPrimary;
    private static readonly Color Speed1_5xBgColor = new Color(24f / 255f, 52f / 255f, 44f / 255f, 0.96f);
    private static readonly Color Speed1_5xTextColor = UIStyleTokens.StatePositive;
    private static readonly Color Speed2xBgColor = UIStyleTokens.PrimaryButtonBackground;
    private static readonly Color Speed2xTextColor = UIStyleTokens.AccentGold;

    [Header("UI Texture")]
    [SerializeField] private Image currencyImage;
    [SerializeField] private Image specialResourceImage;
    [SerializeField] private Image mapButtonImage;
    [SerializeField] private Image deckButtonImage;

    private Player _boundPlayer;
    private CardDeckViewPanel _deckViewPanel;
    private TopHUDDisplayMode _currentDisplayMode = TopHUDDisplayMode.Hideout;
    private GameObject _goldGroupObject;
    private GameObject _memorySharpGroupObject;
    private RectTransform _memorySharpRect;
    private Vector2 _goldAnchoredPos;
    private Vector2 _memorySharpDungeonAnchoredPos;
    private bool _hasCachedCurrencyPositions;

    /// <summary>
    /// 현재 상단 HUD에 적용된 표시 모드(은신처 / 던전)입니다.
    /// </summary>
    public TopHUDDisplayMode CurrentDisplayMode => _currentDisplayMode;

    private void Awake()
    {
        blockWorldInput = false;

        if (playerRelicUI == null)
        {
            Debug.LogError("[TopHUDPanel] playerRelicUI가 바인딩되지 않았습니다! TopHUDPanel 프리팹 설정을 확인하세요.", this);
        }

        EnsureTierLayoutReferences();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        GameSceneManager.OnSceneLocationChanged -= RefreshLocationAndNavigationState;
        GameSceneManager.OnSceneLocationChanged += RefreshLocationAndNavigationState;
        RunManager.OnRunLocationChanged -= RefreshLocationAndNavigationState;
        RunManager.OnRunLocationChanged += RefreshLocationAndNavigationState;
        RunManager.OnNodeContextChanged -= RefreshNodeReopenButton;
        RunManager.OnNodeContextChanged += RefreshNodeReopenButton;
        UIManager.OnModalStackChanged -= RefreshNodeReopenButton;
        UIManager.OnModalStackChanged += RefreshNodeReopenButton;
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
        LocalizationManager.OnLanguageChanged += HandleLanguageChanged;
        BattleManager.OnBattleSpeedChanged -= RefreshSpeedToggleVisual;
        BattleManager.OnBattleSpeedChanged += RefreshSpeedToggleVisual;
        EnsureTierLayoutReferences();
        EnsureNodeReopenButtonBound();
        RefreshLocationAndNavigationState();
        RefreshNodeReopenButton();
        RefreshSpeedToggleVisual(BattleManager.GlobalBattleSpeed);
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        GameSceneManager.OnSceneLocationChanged -= RefreshLocationAndNavigationState;
        RunManager.OnRunLocationChanged -= RefreshLocationAndNavigationState;
        RunManager.OnNodeContextChanged -= RefreshNodeReopenButton;
        UIManager.OnModalStackChanged -= RefreshNodeReopenButton;
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
        BattleManager.OnBattleSpeedChanged -= RefreshSpeedToggleVisual;
    }

    public override void OnOpen()
    {
        base.OnOpen();
        RunManager.OnNodeContextChanged -= RefreshNodeReopenButton;
        RunManager.OnNodeContextChanged += RefreshNodeReopenButton;
        UIManager.OnModalStackChanged -= RefreshNodeReopenButton;
        UIManager.OnModalStackChanged += RefreshNodeReopenButton;
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
        LocalizationManager.OnLanguageChanged += HandleLanguageChanged;
        EnsureTierLayoutReferences();
        EnsureNodeReopenButtonBound();
        RefreshLocationAndNavigationState();
        RefreshNodeReopenButton();
        RefreshSpeedToggleVisual(BattleManager.GlobalBattleSpeed);
    }

    /// <summary>
    /// 플레이어 인스턴스를 HUD에 바인딩하여 재화 및 유물 갱신 이벤트를 직접 수신합니다.
    /// </summary>
    public void BindPlayer(Player player)
    {
        if (_boundPlayer == player) return;

        UnbindPlayer();
        _boundPlayer = player;

        if (_boundPlayer != null && _boundPlayer.playerStat != null)
        {
            UpdateGold(_boundPlayer.playerStat.InGameCurrencyGold);
            UpdateSpecialResource(_boundPlayer.playerStat.InGameCurrencyMemorySharp);

            _boundPlayer.playerStat.OnGoldChanged += UpdateGold;
            _boundPlayer.playerStat.OnMemorySharpChanged += UpdateSpecialResource;

            if (playerRelicUI != null)
            {
                playerRelicUI.BindPlayer(_boundPlayer);
            }
        }

        // 기본 버튼 클릭 리스너 연결
        SetupHUD(ToggleExploreMap, ToggleDeckView);
        EnsureTierLayoutReferences();
        EnsureNodeReopenButtonBound();
        RefreshLocationAndNavigationState();
        RefreshNodeReopenButton();
    }

    /// <summary>
    /// 등록된 플레이어 스탯 이벤트 구독을 해제합니다.
    /// </summary>
    public void UnbindPlayer()
    {
        if (_boundPlayer != null && _boundPlayer.playerStat != null)
        {
            _boundPlayer.playerStat.OnGoldChanged -= UpdateGold;
            _boundPlayer.playerStat.OnMemorySharpChanged -= UpdateSpecialResource;

            if (playerRelicUI != null)
            {
                playerRelicUI.BindPlayer(null);
            }
        }
        _boundPlayer = null;
    }

    private void OnDestroy()
    {
        GameSceneManager.OnSceneLocationChanged -= RefreshLocationAndNavigationState;
        RunManager.OnRunLocationChanged -= RefreshLocationAndNavigationState;
        RunManager.OnNodeContextChanged -= RefreshNodeReopenButton;
        UIManager.OnModalStackChanged -= RefreshNodeReopenButton;
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
        BattleManager.OnBattleSpeedChanged -= RefreshSpeedToggleVisual;

        if (proceedNextButton != null)
        {
            proceedNextButton.onClick.RemoveListener(HandleProceedNextClicked);
        }

        if (nodeReopenButton != null)
        {
            nodeReopenButton.onClick.RemoveListener(HandleNodeReopenClicked);
        }
        UnbindPlayer();
    }

    /// <summary>
    /// 전체화면 덱 보기 창을 토글합니다.
    /// </summary>
    public void ToggleDeckView()
    {
        if (UIManager.instance == null) return;

        if (_deckViewPanel == null)
        {
            GameObject obj = UIManager.instance.OpenUI(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, false);
            if (obj != null)
            {
                _deckViewPanel = obj.GetComponent<CardDeckViewPanel>();
            }
        }

        if (_deckViewPanel != null)
        {
            if (_deckViewPanel.gameObject.activeSelf)
            {
                _deckViewPanel.Close();
            }
            else
            {
                _deckViewPanel.uiLayerType = UILayerType.Popup;
                UIManager.instance.PushActiveUIPanel(_deckViewPanel);
                _deckViewPanel.OpenMasterDeck();
            }
        }
    }

    /// <summary>
    /// 탐색 맵(ExploreMap) 창을 토글합니다.
    /// </summary>
    public void ToggleExploreMap()
    {
        if (UIManager.instance == null) return;
        if (_currentDisplayMode != TopHUDDisplayMode.Dungeon) return;
        if (GameSceneManager.instance != null && !GameSceneManager.instance.isInDungeon) return;

        ExploreMapUI exploreMapUI = UIManager.instance.GetUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP);
        if (exploreMapUI != null && exploreMapUI.gameObject.activeSelf)
        {
            exploreMapUI.Close();
            return;
        }

        if (RunManager.instance != null)
        {
            RunManager.instance.OpenOrShowExploreMap(15);
            return;
        }

        // RunManager가 존재하지 않는 예외 상황에서의 안전 폴백 (Popup 레이어로 전투 UI 상위에 표시)
        if (exploreMapUI == null)
        {
            exploreMapUI = UIManager.instance.OpenUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP, UILayerType.Popup, false);
        }

        if (exploreMapUI != null)
        {
            ExploreMapData activeMapData = (RunManager.instance != null && RunManager.instance.exploreMapManager != null)
                ? RunManager.instance.exploreMapManager.MapData
                : null;
            if (exploreMapUI.MapNodes == null || exploreMapUI.MapNodes.Count == 0 || !exploreMapUI.IsSyncedWithMapData(activeMapData))
            {
                exploreMapUI.CreateExploreMap(15);
            }
            UIManager.instance.PushActiveUIPanel(exploreMapUI);
        }
    }

    public void SetupHUD(Action onMapClicked, Action onDeckClicked)
    {
        if (mapButton != null)
        {
            mapButton.onClick.RemoveAllListeners();
            mapButton.onClick.AddListener(() => onMapClicked?.Invoke());
        }
        else
        {
            Debug.LogWarning("Map button is not assigned");
        }

        if (deckButton != null)
        {
            deckButton.onClick.RemoveAllListeners();
            deckButton.onClick.AddListener(() => onDeckClicked?.Invoke());
        }
        else
        {
            Debug.LogWarning("Deck button is not assigned");
        }

        BindPauseMenuButton();
        BindSpeedToggleButton();

        if (AssetCacheManager.instance != null)
        {
            UpdateUIImage();
        }
    }

    private void BindPauseMenuButton()
    {
        if (pauseMenuButton != null)
        {
            pauseMenuButton.onClick.RemoveListener(OpenPauseMenu);
            pauseMenuButton.onClick.AddListener(OpenPauseMenu);
        }
    }

    private void BindSpeedToggleButton()
    {
        if (speedToggleButton != null)
        {
            speedToggleButton.onClick.RemoveListener(HandleSpeedToggleClicked);
            speedToggleButton.onClick.AddListener(HandleSpeedToggleClicked);
        }
    }

    private void HandleSpeedToggleClicked()
    {
        BattleManager.CycleGlobalBattleSpeed();
    }

    private void RefreshSpeedToggleVisual(float speed)
    {
        if (this == null)
        {
            BattleManager.OnBattleSpeedChanged -= RefreshSpeedToggleVisual;
            return;
        }

        string speedLabel;
        Color bgColor;
        Color textColor;

        if (Mathf.Approximately(speed, 2.0f) || speed > 1.75f)
        {
            speedLabel = "배속: 2x";
            bgColor = Speed2xBgColor;
            textColor = Speed2xTextColor;
        }
        else if (Mathf.Approximately(speed, 1.5f) || speed > 1.25f)
        {
            speedLabel = "배속: 1.5x";
            bgColor = Speed1_5xBgColor;
            textColor = Speed1_5xTextColor;
        }
        else
        {
            speedLabel = "배속: 1x";
            bgColor = Speed1xBgColor;
            textColor = Speed1xTextColor;
        }

        if (speedToggleText != null)
        {
            speedToggleText.text = speedLabel;
            speedToggleText.color = textColor;
        }

        if (speedToggleBgImage != null)
        {
            speedToggleBgImage.color = bgColor;
        }
    }

    /// <summary>
    /// 일시정지/설정 메뉴(PauseMenuPanel)를 토글하거나 엽니다.
    /// </summary>
    public void OpenPauseMenu()
    {
        if (UIManager.instance == null) return;

        PauseMenuPanel pausePanel = UIManager.instance.GetUI<PauseMenuPanel>(UIConstants.PANEL_PAUSE_MENU);
        if (pausePanel != null && pausePanel.gameObject.activeInHierarchy)
        {
            pausePanel.Close();
            return;
        }

        UIManager.instance.OpenPauseMenu();
    }

    /// <summary>
    /// 상단 HUD의 표시 모드(은신처 / 던전)를 전환하고 구역별 요소 표시·숨김 및 중앙 위치명을 동기화합니다.
    /// </summary>
    public void SetDisplayMode(TopHUDDisplayMode mode)
    {
        if (this == null)
        {
            return;
        }

        EnsureTierLayoutReferences();
        ApplyDisplayMode(mode);
    }

    /// <summary>
    /// 현재 구역(은신처 vs 던전/층)에 따라 상단 HUD 표시 모드, 중앙 위치 표시 텍스트, 던전 전용 요소 활성 상태를 갱신합니다.
    /// </summary>
    public void RefreshLocationAndNavigationState()
    {
        if (this == null)
        {
            GameSceneManager.OnSceneLocationChanged -= RefreshLocationAndNavigationState;
            RunManager.OnRunLocationChanged -= RefreshLocationAndNavigationState;
            return;
        }

        EnsureTierLayoutReferences();
        ApplyDisplayMode(ResolveDisplayModeFromSceneState());
    }

    private TopHUDDisplayMode ResolveDisplayModeFromSceneState()
    {
        if (GameSceneManager.instance != null)
        {
            return GameSceneManager.instance.isInDungeon
                ? TopHUDDisplayMode.Dungeon
                : TopHUDDisplayMode.Hideout;
        }

        if (HideoutManager.instance != null)
        {
            return TopHUDDisplayMode.Hideout;
        }

        if (RunManager.instance != null)
        {
            return TopHUDDisplayMode.Dungeon;
        }

        return TopHUDDisplayMode.Hideout;
    }

    private void ApplyDisplayMode(TopHUDDisplayMode mode)
    {
        _currentDisplayMode = mode;
        bool isDungeonMode = mode == TopHUDDisplayMode.Dungeon;

        // 던전 전용 요소: 골드, 배속, 탐험 지도 버튼
        if (_goldGroupObject != null)
        {
            SetGameObjectActive(_goldGroupObject, isDungeonMode);
        }
        else
        {
            if (goldText != null)
            {
                SetGameObjectActive(goldText.gameObject, isDungeonMode);
            }

            if (currencyImage != null)
            {
                SetGameObjectActive(currencyImage.gameObject, isDungeonMode);
            }
        }

        if (_memorySharpGroupObject != null)
        {
            SetGameObjectActive(_memorySharpGroupObject, true);
        }

        if (_hasCachedCurrencyPositions && _memorySharpRect != null)
        {
            _memorySharpRect.anchoredPosition = isDungeonMode
                ? _memorySharpDungeonAnchoredPos
                : _goldAnchoredPos;
        }

        if (speedToggleButton != null)
        {
            SetGameObjectActive(speedToggleButton.gameObject, isDungeonMode);
        }

        if (mapButton != null)
        {
            SetGameObjectActive(mapButton.gameObject, isDungeonMode);
            mapButton.interactable = isDungeonMode;
        }

        // 은신처·던전 공용 요소: 유물 바, 덱 보기, 메뉴
        if (playerRelicUI != null)
        {
            SetGameObjectActive(playerRelicUI.gameObject, true);
        }

        if (deckButton != null)
        {
            SetGameObjectActive(deckButton.gameObject, true);
        }

        if (pauseMenuButton != null)
        {
            SetGameObjectActive(pauseMenuButton.gameObject, true);
        }

        RefreshNodeReopenButton();

        if (locationFloorText == null)
        {
            return;
        }

        if (!isDungeonMode)
        {
            locationFloorText.text = "은신처";
            return;
        }

        string stageRaw = null;
        int floor = 1;

        if (RunManager.instance != null)
        {
            stageRaw = RunManager.instance.currentMapName;
            floor = Mathf.Max(1, RunManager.instance.currentExploreMapFloor + 1);

            if (string.IsNullOrEmpty(stageRaw) &&
                RunManager.instance.currentStage != null &&
                RunManager.instance.currentStage.currentMapData != null)
            {
                stageRaw = RunManager.instance.currentStage.currentMapData.locationType.ToString();
            }
        }

        string stageDisplay = FormatStageDisplayName(stageRaw);
        locationFloorText.text = $"{stageDisplay} - {floor}F";
    }

    private static void SetGameObjectActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active)
        {
            target.SetActive(active);
        }
    }

    private void HandleLanguageChanged(string _)
    {
        RefreshNodeReopenButton();
    }

    private void EnsureNodeReopenButtonBound()
    {
        if (proceedNextButton != null && proceedNextButtonText == null)
        {
            proceedNextButtonText = proceedNextButton.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        if (proceedNextButton != null)
        {
            proceedNextButton.onClick.RemoveListener(HandleProceedNextClicked);
            proceedNextButton.onClick.AddListener(HandleProceedNextClicked);
        }

        if (nodeReopenButton != null && nodeReopenButtonText == null)
        {
            nodeReopenButtonText = nodeReopenButton.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        if (nodeReopenButton != null)
        {
            nodeReopenButton.onClick.RemoveListener(HandleNodeReopenClicked);
            nodeReopenButton.onClick.AddListener(HandleNodeReopenClicked);
        }

        if (bottomRightActionGroup == null)
        {
            if (proceedNextButton != null && proceedNextButton.transform.parent != null && proceedNextButton.transform.parent != transform)
            {
                bottomRightActionGroup = proceedNextButton.transform.parent as RectTransform;
            }
            else if (nodeReopenButton != null && nodeReopenButton.transform.parent != null && nodeReopenButton.transform.parent != transform)
            {
                bottomRightActionGroup = nodeReopenButton.transform.parent as RectTransform;
            }
        }
    }

    public void RefreshNodeReopenButton()
    {
        if (this == null)
        {
            RunManager.OnNodeContextChanged -= RefreshNodeReopenButton;
            UIManager.OnModalStackChanged -= RefreshNodeReopenButton;
            LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
            return;
        }

        EnsureNodeReopenButtonBound();

        bool inDungeon = _currentDisplayMode == TopHUDDisplayMode.Dungeon &&
                         (GameSceneManager.instance == null || GameSceneManager.instance.isInDungeon);
        bool inBattle = RunManager.instance != null &&
                        ((RunManager.instance.currentStage != null &&
                          RunManager.instance.currentStage.currentMapState == MapState.Battle) ||
                         (RunManager.instance.battleManager != null &&
                          RunManager.instance.battleManager.battleState != BattleState.None &&
                          RunManager.instance.battleManager.battleState != BattleState.BattleEnd));
        bool isDialogueActive = DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive;
        bool hasBlockingModal = HasBlockingModalOpen();

        bool layoutChanged = false;

        // 1. 상단 슬롯: '다음으로 진행' 버튼 (ExploreMapUI 열기, 미수령 보상이 남아 있어도 보상 확인 버튼 위쪽에 병존 노출)
        if (proceedNextButton != null)
        {
            bool showProceedNext = !inBattle &&
                                   inDungeon &&
                                   !isDialogueActive &&
                                   !hasBlockingModal &&
                                   RunManager.instance != null &&
                                   RunManager.instance.CanProceedToNextNode;

            if (proceedNextButton.gameObject.activeSelf != showProceedNext)
            {
                proceedNextButton.gameObject.SetActive(showProceedNext);
                layoutChanged = true;
            }

            if (showProceedNext && proceedNextButtonText != null)
            {
                proceedNextButtonText.text = LocalizationManager.GetOrDefault(ProceedNextLocalizationKey, ProceedNextDefaultLabel);
            }
        }

        // 2. 하단 슬롯: '보상 확인(N)' / '재입장' 버튼 (양쪽 분기 모두 !isDialogueActive 및 전면 모달 차단 보장)
        if (nodeReopenButton != null)
        {
            bool showPendingRewards = !inBattle &&
                                      inDungeon &&
                                      !isDialogueActive &&
                                      !hasBlockingModal &&
                                      RunManager.instance != null &&
                                      RunManager.instance.CanReopenPendingRewards;

            bool showShopReopen = !showPendingRewards &&
                                  !inBattle &&
                                  inDungeon &&
                                  !isDialogueActive &&
                                  !hasBlockingModal &&
                                  RunManager.instance != null &&
                                  RunManager.instance.CanReopenCurrentNodeShop;

            bool showReopen = showPendingRewards || showShopReopen;
            if (nodeReopenButton.gameObject.activeSelf != showReopen)
            {
                nodeReopenButton.gameObject.SetActive(showReopen);
                layoutChanged = true;
            }

            if (showPendingRewards && nodeReopenButtonText != null)
            {
                nodeReopenButtonText.text = $"보상 확인({RunManager.instance.PendingRewardCount})";
            }
            else if (showShopReopen && nodeReopenButtonText != null)
            {
                nodeReopenButtonText.text = "재입장";
            }
        }

        if (layoutChanged && bottomRightActionGroup != null)
        {
            LayoutRebuilder.MarkLayoutForRebuild(bottomRightActionGroup);
        }
    }

    private static bool HasBlockingModalOpen()
    {
        if (IsRewardListOpen() || IsShopPanelOpen() || IsExploreMapOpen() || IsPauseMenuOpen())
        {
            return true;
        }

        if (UIManager.instance != null)
        {
            return UIManager.instance.HasActivePopup || UIManager.instance.IsWorldInputBlocked;
        }

        return false;
    }

    private static bool IsExploreMapOpen()
    {
        if (UIManager.instance == null)
        {
            return false;
        }

        ExploreMapUI panel = UIManager.instance.GetUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP);
        return panel != null && panel.IsPanelOpen && panel.gameObject.activeInHierarchy;
    }

    private static bool IsPauseMenuOpen()
    {
        if (UIManager.instance == null)
        {
            return false;
        }

        PauseMenuPanel panel = UIManager.instance.GetUI<PauseMenuPanel>(UIConstants.PANEL_PAUSE_MENU);
        return panel != null && panel.gameObject.activeInHierarchy;
    }

    private static bool IsRewardListOpen()
    {
        if (UIManager.instance == null)
        {
            return false;
        }

        RewardListUIHandler panel = UIManager.instance.GetUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST);
        return panel != null && panel.IsPanelOpen && panel.gameObject.activeInHierarchy;
    }

    private static bool IsShopPanelOpen()
    {
        if (UIManager.instance == null)
        {
            return false;
        }

        ShopPanel panel = UIManager.instance.GetUI<ShopPanel>(UIConstants.PANEL_SHOP_NPC);
        return panel != null && panel.IsPanelOpen && panel.gameObject.activeInHierarchy;
    }

    private void HandleProceedNextClicked()
    {
        if (RunManager.instance == null || !RunManager.instance.CanProceedToNextNode)
        {
            return;
        }

        ToggleExploreMap();
    }

    private void HandleNodeReopenClicked()
    {
        if (RunManager.instance == null)
        {
            return;
        }

        if (RunManager.instance.CanReopenPendingRewards)
        {
            RunManager.instance.OpenPendingRewardUI();
        }
        else if (RunManager.instance.CanReopenCurrentNodeShop)
        {
            RunManager.instance.ReopenCurrentNodeShop();
        }
    }

    private static string FormatStageDisplayName(string rawStage)
    {
        if (string.IsNullOrEmpty(rawStage))
        {
            return "던전";
        }

        switch (rawStage)
        {
            case "Temple":
                return "사원 (Temple)";
            case "Dungeon":
                return "던전 (Dungeon)";
            case "Dock":
                return "항구 (Dock)";
            case "Hideout":
                return "은신처";
            default:
                return rawStage;
        }
    }

    private void EnsureTierLayoutReferences()
    {
        if (_goldGroupObject == null)
        {
            if (goldText != null && currencyImage != null &&
                goldText.transform.parent != null &&
                goldText.transform.parent == currencyImage.transform.parent &&
                goldText.transform.parent != transform)
            {
                _goldGroupObject = goldText.transform.parent.gameObject;
            }
            else if (goldText != null && goldText.transform.parent != null && goldText.transform.parent.name == "Gold")
            {
                _goldGroupObject = goldText.transform.parent.gameObject;
            }
        }

        if (_memorySharpGroupObject == null)
        {
            if (specialResourceText != null && specialResourceImage != null &&
                specialResourceText.transform.parent != null &&
                specialResourceText.transform.parent == specialResourceImage.transform.parent &&
                specialResourceText.transform.parent != transform)
            {
                _memorySharpGroupObject = specialResourceText.transform.parent.gameObject;
            }
            else if (specialResourceText != null && specialResourceText.transform.parent != null && specialResourceText.transform.parent.name == "MemorySharp")
            {
                _memorySharpGroupObject = specialResourceText.transform.parent.gameObject;
            }
        }

        if (!_hasCachedCurrencyPositions && _goldGroupObject != null && _memorySharpGroupObject != null)
        {
            RectTransform goldRect = _goldGroupObject.transform as RectTransform;
            RectTransform memorySharpRect = _memorySharpGroupObject.transform as RectTransform;
            if (goldRect != null && memorySharpRect != null && goldRect.parent == memorySharpRect.parent)
            {
                _goldAnchoredPos = goldRect.anchoredPosition;
                _memorySharpDungeonAnchoredPos = memorySharpRect.anchoredPosition;
                _memorySharpRect = memorySharpRect;
                _hasCachedCurrencyPositions = true;
            }
        }

        if (speedToggleButton != null)
        {
            if (speedToggleText == null)
            {
                speedToggleText = speedToggleButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }
            if (speedToggleBgImage == null)
            {
                speedToggleBgImage = speedToggleButton.GetComponent<Image>();
            }
        }

        BindPauseMenuButton();
        BindSpeedToggleButton();
    }

    public void UpdateGold(int amount)
    {
        if (goldText != null)
        {
            goldText.text = amount.ToString();
        }
    }

    public void UpdateSpecialResource(int amount)
    {
        if (specialResourceText != null)
        {
            specialResourceText.text = amount.ToString();
        }
    }

    private void UpdateUIImage()
    {
        if (AssetCacheManager.instance == null) return;

        if (currencyImage != null)
        {
            if (AssetCacheManager.instance.TryGetTexture("Gold", out Sprite goldTexture))
            {
                currencyImage.sprite = goldTexture;
            }
            else
            {
                Debug.LogWarning("Failed to load Texture_UI_Gold");
            }
        }

        if (specialResourceImage != null)
        {
            if (AssetCacheManager.instance.TryGetTexture("MemoryShard", out Sprite shardTexture))
            {
                specialResourceImage.sprite = shardTexture;
            }
            else
            {
                Debug.LogWarning("Failed to load Texture_UI_MemoryShard");
            }
        }

        if (mapButtonImage != null)
        {
            if (AssetCacheManager.instance.TryGetTexture("MapButtonIcon", out Sprite mapButtonIconTexture))
            {
                mapButtonImage.sprite = mapButtonIconTexture;
            }
            else if (AssetCacheManager.instance.TryGetTexture("ExploreMapTexture", out Sprite exploreMapTexture))
            {
                mapButtonImage.sprite = exploreMapTexture;
            }
            else
            {
                Debug.LogWarning("Failed to load Texture_UI_MapButtonIcon");
            }
        }

        if (deckButtonImage != null)
        {
            if (AssetCacheManager.instance.TryGetTexture("DeckButtonIcon", out Sprite deckButtonIconTexture))
            {
                deckButtonImage.sprite = deckButtonIconTexture;
            }
            else
            {
                Debug.LogWarning("Failed to load Texture_UI_DeckButtonIcon");
            }
        }
    }
}
