using GameItem.Types;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using XLua;

// XLua에서 C# 호출을 프록시로 받아오기 위한 델리게이트 정의
[CSharpCallLua]
public delegate bool CanSelectDialogueChoice(DialogueManager dm);

[CSharpCallLua]
public delegate bool IsDialogueChoiceVisible(DialogueManager dm);

[CSharpCallLua]
public delegate void ExecuteDialogueChoice(DialogueManager dm);

[CSharpCallLua]
public delegate string GetDialogueChoiceDescription(DialogueManager dm);

/// <summary>
/// 다이얼로그 UI 표시, 지문 출력 및 선택지 분기 처리를 전담하는 L4 UI 매니저입니다.
/// 인게임 게임플레이 액션(보상, 회복, 전투 등)은 DialogueActionExecutor로 위임합니다.
/// </summary>
public class DialogueManager : MonoBehaviour
{
    public static DialogueManager Instance { get; private set; }
    public bool IsDialogueActive => activeDialogue != null;

    /// <summary>
    /// 외부 시스템(유물, 퀘스트, 상태 효과 등)에서 다이얼로그 선택지를 동적으로 추가할 수 있는 이벤트 훅입니다.
    /// </summary>
    public static event Action<DialogueNode, List<ChoiceData>> OnPopulateChoices;

    private DialogueUI dialogueUI;

    private DialogueData activeDialogue;
    private DialogueRouteData activeRoute;
    private Dictionary<string, DialogueNode> nodeMap = new Dictionary<string, DialogueNode>();
    private DialogueNode currentNode;
    private int currentLineIndex = 0;

    private readonly DialogueActionExecutor actionExecutor = new DialogueActionExecutor();

    private string luaNextNodeOverride = null;
    private bool endDialogueTriggered = false;
    private bool _isWaitingForChoice = false;
    private bool _pendingMarkActiveInteractableUsed = false;
    private bool _rewardSpawnedDuringDialogue = false;
    private bool _narrativeStateMutatedDuringDialogue = false;

    private readonly struct PreparedChoice
    {
        public readonly ChoiceData data;
        public readonly string extraDesc;
        public readonly bool isSelectable;

        public PreparedChoice(ChoiceData data, string extraDesc, bool isSelectable)
        {
            this.data = data;
            this.extraDesc = extraDesc;
            this.isSelectable = isSelectable;
        }
    }

    public bool IsWaitingForChoice => _isWaitingForChoice;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("[DialogueManager] 중복 DialogueManager 인스턴스가 감지되어 컴포넌트를 제거합니다.");
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                DestroyImmediate(this);
                return;
            }
#endif
            Destroy(this);
        }
    }

    private void OnDestroy()
    {
        if (dialogueUI != null)
        {
            dialogueUI.OnAdvanceRequested -= HandleAdvanceRequested;
        }

        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void EnsureDialogueUI()
    {
        if (dialogueUI != null) return;

        if (UIManager.instance == null)
        {
            Debug.LogError("[DialogueManager] UIManager.instance가 null이라 DialogueUI를 열 수 없습니다.");
            return;
        }

        DialogueUI opened = UIManager.instance.OpenUI<DialogueUI>(UIConstants.PANEL_DIALOGUE, UILayerType.Normal, false);
        if (opened == null)
        {
            Debug.LogError("[DialogueManager] UIManager를 통해 DialogueUI를 획득하지 못했습니다. Addressables(UI_Prefabs) 및 UIConstants.PANEL_DIALOGUE 등록을 확인하세요.");
            return;
        }

        dialogueUI = opened;
        dialogueUI.OnAdvanceRequested -= HandleAdvanceRequested;
        dialogueUI.OnAdvanceRequested += HandleAdvanceRequested;
    }

    public InteractableObject ActiveInteractable { get; private set; }
    public DialogueRouteData ActiveRoute => activeRoute;

    /// <summary>
    /// 하데스식 대화 라우터 단일 진입점입니다.
    /// 호출부는 targetKey(예: "Hideout_Ascetic", "Restore_Bonfire_Data")만 전달하고,
    /// 라우터가 우선순위·저장형 플래그·동적 상태 조건·luaPredicate를 평가해 최적의 대화를 시작합니다.
    /// </summary>
    public bool StartRoutedDialogue(
        string targetKey,
        InteractableObject trigger = null,
        string fallbackDialogueId = null,
        bool skipFallbackWhenUsedWithoutUsedNode = false)
    {
        var context = new NarrativeConditionContext
        {
            TargetKey = targetKey ?? string.Empty,
            InteractableId = (trigger != null && trigger.InteractableData != null)
                ? trigger.InteractableData.interactableID
                : string.Empty,
            IsInteractableUsed = trigger != null && trigger.IsUsed
        };

        DialogueRouteResolution resolution = NarrativeRuntimeConditions.ResolveRuntimeRoute(
            targetKey,
            context,
            fallbackDialogueId);

        if (!resolution.Matched || string.IsNullOrEmpty(resolution.DialogueId))
        {
            return false;
        }

        if (ModLoader.Instance == null ||
            ModLoader.Instance.DialogueDatabase == null ||
            !ModLoader.Instance.DialogueDatabase.TryGetValue(resolution.DialogueId, out DialogueData dialogueData) ||
            dialogueData == null)
        {
            Debug.LogError($"[DialogueManager] 라우팅된 다이얼로그 데이터를 찾을 수 없습니다: {resolution.DialogueId} (targetKey={targetKey})");
            return false;
        }

        if (skipFallbackWhenUsedWithoutUsedNode &&
            resolution.IsFallback &&
            trigger != null &&
            trigger.IsUsed &&
            !HasDialogueNode(dialogueData, resolution.OverrideStartNodeId))
        {
            Debug.Log($"[DialogueManager] 이미 사용 완료된 상호작용 오브젝트입니다: {context.InteractableId}");
            return true;
        }

        StartDialogueInternal(dialogueData, trigger, resolution.OverrideStartNodeId, resolution.MatchedRoute);
        return IsDialogueActive;
    }

    /// <summary>
    /// 외부(예: NPCInteraction)에서 다이얼로그 대화를 개시할 때 호출하는 진입점입니다.
    /// </summary>
    public void StartDialogue(DialogueData data, InteractableObject trigger = null, string overrideStartNodeID = null)
    {
        StartDialogueInternal(data, trigger, overrideStartNodeID, matchedRoute: null);
    }

    private void StartDialogueInternal(
        DialogueData data,
        InteractableObject trigger,
        string overrideStartNodeID,
        DialogueRouteData matchedRoute)
    {
        if (data == null)
        {
            Debug.LogWarning("[DialogueManager] StartDialogue 호출에 빈 데이터가 들어왔습니다.");
            return;
        }

        EnsureDialogueUI();
        if (dialogueUI == null)
        {
            Debug.LogError("[DialogueManager] DialogueUI를 초기화할 수 없어 대화를 시작하지 못했습니다.");
            return;
        }

        ResetRuntimeState();

        ActiveInteractable = trigger;
        activeDialogue = data;
        activeRoute = matchedRoute;
        nodeMap.Clear();
        if (data.nodes != null)
        {
            foreach (var node in data.nodes)
            {
                if (node != null && !string.IsNullOrEmpty(node.nodeID))
                {
                    nodeMap[node.nodeID] = node;
                }
            }
        }

        // 대화 시작 시 열람 이력 기록 (라우트의 markDialogueSeenOnStart == false 인 경우에만 생략)
        bool shouldMarkSeen = matchedRoute == null || matchedRoute.markDialogueSeenOnStart;
        if (shouldMarkSeen && !string.IsNullOrEmpty(data.dialogueID))
        {
            if (actionExecutor.MarkDialogueSeen(data.dialogueID))
            {
                _narrativeStateMutatedDuringDialogue = true;
            }
        }

        dialogueUI.ResetDialogueVisuals();
        dialogueUI.Open();

        if (RunManager.instance != null)
        {
            RunManager.instance.NotifyNodeContextChanged();
        }

        string initialNodeID = !string.IsNullOrEmpty(overrideStartNodeID) && nodeMap.ContainsKey(overrideStartNodeID)
            ? overrideStartNodeID
            : data.startNodeID;
        GoToNode(initialNodeID);
    }

    private static bool HasDialogueNode(DialogueData data, string nodeID)
    {
        if (data == null || data.nodes == null || string.IsNullOrEmpty(nodeID))
        {
            return false;
        }

        for (int i = 0; i < data.nodes.Count; i++)
        {
            DialogueNode node = data.nodes[i];
            if (node != null && string.Equals(node.nodeID, nodeID, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 특정 다이얼로그 노드 상태로 전이합니다.
    /// </summary>
    public void GoToNode(string nodeID)
    {
        if (string.IsNullOrEmpty(nodeID) || !nodeMap.ContainsKey(nodeID))
        {
            EndDialogue();
            return;
        }

        if (LuaManager.Instance != null)
        {
            LuaManager.Instance.ResetAllChoiceStates();
        }

        currentNode = nodeMap[nodeID];
        currentLineIndex = 0;
        luaNextNodeOverride = null;
        endDialogueTriggered = false;

        ShowNextLineOrChoices();
    }

    private void ResetRuntimeState()
    {
        if (LuaManager.Instance != null)
        {
            LuaManager.Instance.ResetAllChoiceStates();
        }

        currentNode = null;
        currentLineIndex = 0;
        isDialoguePaused = false;
        pendingNextNodeID = null;
        _pendingMarkActiveInteractableUsed = false;
        _rewardSpawnedDuringDialogue = false;
        _narrativeStateMutatedDuringDialogue = false;
        luaNextNodeOverride = null;
        endDialogueTriggered = false;
        _isWaitingForChoice = false;
    }

    /// <summary>
    /// 대사의 다음 줄을 순차적으로 출력하거나, 대사가 전부 끝났다면 선택지를 세팅합니다.
    /// </summary>
    public void ShowNextLineOrChoices()
    {
        if (currentNode == null || dialogueUI == null) return;

        dialogueUI.SetSpeaker(currentNode.speakerName);

        if (currentNode.lines != null && currentLineIndex < currentNode.lines.Count)
        {
            _isWaitingForChoice = false;
            dialogueUI.SetChoiceMode(false);
            dialogueUI.ClearChoiceButton();
            dialogueUI.SetDescription(currentNode.lines[currentLineIndex]);
            dialogueUI.ConfigureAdvanceButton(HandleAdvanceRequested);
        }
        else
        {
            SetupChoiceButtons();
        }
    }

    private void HandleAdvanceRequested()
    {
        if (!IsDialogueActive || isDialoguePaused || currentNode == null || _isWaitingForChoice)
        {
            return;
        }

        if (dialogueUI != null && dialogueUI.IsTyping)
        {
            dialogueUI.SkipTyping();
            return;
        }

        if (currentNode.lines != null && currentLineIndex < currentNode.lines.Count)
        {
            currentLineIndex++;
            ShowNextLineOrChoices();
        }
    }

    /// <summary>
    /// 선택지 UI를 동적으로 생성하고 이벤트 리스너를 매핑합니다.
    /// </summary>
    private void SetupChoiceButtons()
    {
        List<ChoiceData> choicesToDisplay = new List<ChoiceData>();
        if (currentNode.choices != null)
        {
            choicesToDisplay.AddRange(currentNode.choices);
        }

        OnPopulateChoices?.Invoke(currentNode, choicesToDisplay);

        List<PreparedChoice> visibleChoices = new List<PreparedChoice>(choicesToDisplay.Count);
        foreach (var choice in choicesToDisplay)
        {
            if (choice == null)
            {
                continue;
            }

            string extraDesc = string.Empty;
            bool isSelectable = true;

            if (!string.IsNullOrEmpty(choice.luaScript))
            {
                TryGetChoiceCallbacks(choice.luaScript, out var canSelect, out var getDesc, out _, out var isVisible);
                if (isVisible != null && !isVisible(this))
                {
                    continue;
                }
                if (getDesc != null)
                {
                    extraDesc = getDesc(this) ?? string.Empty;
                }
                if (canSelect != null)
                {
                    isSelectable = canSelect(this);
                }
            }

            visibleChoices.Add(new PreparedChoice(choice, extraDesc, isSelectable));
        }

        // 대화 중 보상이 생성되었고 남은 선택지가 순수 종료('지나간다.' 등)뿐이면 선택지 모드를 거치지 않고 즉시 보상 화면으로 전환합니다.
        if (ShouldAutoEndForPendingReward(visibleChoices))
        {
            _isWaitingForChoice = false;
            EndDialogue();
            return;
        }

        _isWaitingForChoice = true;
        dialogueUI.ClearChoiceButton();
        dialogueUI.SetChoiceMode(true);

        if (choicesToDisplay.Count == 0)
        {
            Button closeBtn = dialogueUI.CreateChoiceButton("대화를 끝마친다.", string.Empty, isSelectable: true, staggerIndex: 0);
            if (closeBtn != null)
            {
                closeBtn.onClick.AddListener(EndDialogue);
            }
            return;
        }

        int visibleIndex = 0;
        for (int i = 0; i < visibleChoices.Count; i++)
        {
            PreparedChoice prepared = visibleChoices[i];
            ChoiceData choice = prepared.data;
            Button choiceBtn = dialogueUI.CreateChoiceButton(choice.description, prepared.extraDesc, prepared.isSelectable, visibleIndex);
            if (choiceBtn != null)
            {
                choiceBtn.onClick.AddListener(() => OnChoiceClicked(choice));
                visibleIndex++;
            }
        }
    }

    private bool ShouldAutoEndForPendingReward(List<PreparedChoice> visibleChoices)
    {
        if (!_rewardSpawnedDuringDialogue || isDialoguePaused)
        {
            return false;
        }

        if (RunManager.instance == null || !RunManager.instance.HasPendingRewards)
        {
            return false;
        }

        if (visibleChoices.Count == 0)
        {
            return true;
        }

        if (visibleChoices.Count == 1)
        {
            PreparedChoice onlyChoice = visibleChoices[0];
            if (onlyChoice.isSelectable &&
                string.IsNullOrEmpty(onlyChoice.data.luaScript) &&
                IsTerminalNodeID(onlyChoice.data.nextNodeID))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsTerminalNodeID(string nodeID)
    {
        return string.IsNullOrEmpty(nodeID) ||
               nodeID == "END_DIALOGUE" ||
               !nodeMap.ContainsKey(nodeID);
    }

    public void MarkRewardSpawnedDuringDialogue()
    {
        if (IsDialogueActive)
        {
            _rewardSpawnedDuringDialogue = true;
        }
    }

    private bool isDialoguePaused = false;
    public bool IsDialoguePaused => isDialoguePaused;
    private string pendingNextNodeID = null;

    public void PauseDialogue()
    {
        isDialoguePaused = true;
        if (dialogueUI != null && dialogueUI.gameObject.activeSelf)
        {
            dialogueUI.Close();
        }
    }

    public void ResumeDialogue()
    {
        if (!isDialoguePaused) return;
        isDialoguePaused = false;

        if (dialogueUI != null)
        {
            dialogueUI.Open();
        }

        if (_pendingMarkActiveInteractableUsed)
        {
            _pendingMarkActiveInteractableUsed = false;
            actionExecutor.MarkActiveInteractableUsed(ActiveInteractable);
        }

        if (pendingNextNodeID != null)
        {
            string target = pendingNextNodeID;
            pendingNextNodeID = null;
            ExecuteNodeTransition(target);
        }
    }

    public void CancelPausedChoice()
    {
        if (!isDialoguePaused) return;
        isDialoguePaused = false;
        _pendingMarkActiveInteractableUsed = false;
        pendingNextNodeID = null;
        luaNextNodeOverride = null;
        endDialogueTriggered = false;

        if (dialogueUI != null)
        {
            dialogueUI.Open();
        }

        if (currentNode != null)
        {
            _isWaitingForChoice = true;
            SetupChoiceButtons();
        }
    }

    private void ExecuteNodeTransition(string nodeID)
    {
        if (nodeID == "END_DIALOGUE")
        {
            EndDialogue();
        }
        else
        {
            GoToNode(nodeID);
        }
    }

    private void OnChoiceClicked(ChoiceData choice)
    {
        if (!IsDialogueActive || isDialoguePaused || !_isWaitingForChoice)
        {
            return;
        }

        _isWaitingForChoice = false;
        if (dialogueUI != null)
        {
            dialogueUI.SetChoiceButtonsInteractable(false);
        }

        bool executedLuaScript = !string.IsNullOrEmpty(choice.luaScript);
        if (executedLuaScript)
        {
            TryGetChoiceCallbacks(choice.luaScript, out _, out _, out var execute, out _);
            execute?.Invoke(this);
        }

        string targetNodeID = null;
        if (endDialogueTriggered)
        {
            targetNodeID = "END_DIALOGUE";
        }
        else if (!string.IsNullOrEmpty(luaNextNodeOverride))
        {
            targetNodeID = luaNextNodeOverride;
        }
        else
        {
            targetNodeID = choice.nextNodeID;
        }

        if (isDialoguePaused)
        {
            pendingNextNodeID = targetNodeID;
        }
        else
        {
            if (executedLuaScript &&
                !_pendingMarkActiveInteractableUsed &&
                GameSceneManager.instance != null &&
                GameSceneManager.instance.isInDungeon &&
                RunManager.instance != null)
            {
                RunManager.instance.SaveGame();
            }
            ExecuteNodeTransition(targetNodeID);
        }
    }

    public void EndDialogue()
    {
        EndDialogue(markNodeInteractionFinished: true);
    }

    public void EndDialogue(bool markNodeInteractionFinished)
    {
        bool hadActiveDialogue = activeDialogue != null;
        bool shouldCloseUI = hadActiveDialogue || (dialogueUI != null && dialogueUI.gameObject.activeSelf);
        InteractableObject endedInteractable = ActiveInteractable;
        DialogueRouteData completedRoute = activeRoute;
        bool narrativeMutated = _narrativeStateMutatedDuringDialogue;

        activeDialogue = null;
        activeRoute = null;
        ActiveInteractable = null;
        ResetRuntimeState();

        if (completedRoute != null && actionExecutor.ApplyRouteCompletionFlags(completedRoute))
        {
            narrativeMutated = true;
        }

        if (narrativeMutated && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            RunManager activeRun = GameSceneManager.instance.isInDungeon ? RunManager.instance : null;
            SaveSystem.TrySaveGame(activeRun, GameSceneManager.instance.currentSaveSlot, out _);
        }

        if (shouldCloseUI && dialogueUI != null)
        {
            dialogueUI.Close();
        }

        if (RunManager.instance != null)
        {
            if (markNodeInteractionFinished && hadActiveDialogue)
            {
                RunManager.instance.NotifyCurrentNodeDialogueEnded(endedInteractable);
            }

            if (RunManager.instance.HasPendingRewards)
            {
                if (RunManager.instance.OpenPendingRewardUI() == null)
                {
                    RunManager.instance.NotifyNodeContextChanged();
                }
            }
            else
            {
                RunManager.instance.NotifyNodeContextChanged();
            }
        }
    }

    private bool TryGetChoiceCallbacks(
        string luaScriptName,
        out CanSelectDialogueChoice canSelect,
        out GetDialogueChoiceDescription getDesc,
        out ExecuteDialogueChoice execute,
        out IsDialogueChoiceVisible isVisible)
    {
        canSelect = null;
        getDesc = null;
        execute = null;
        isVisible = null;

        if (LuaManager.Instance == null)
        {
            Debug.LogError("[DialogueManager] LuaManager.Instance가 초기화되지 않았습니다.");
            return false;
        }

        if (!LuaManager.Instance.TryGetChoiceCallbacks(luaScriptName, out canSelect, out getDesc, out execute, out isVisible))
        {
            Debug.LogError($"[DialogueManager] 사전 로드된 Choice Lua 스크립트를 찾을 수 없습니다: {luaScriptName}");
            return false;
        }

        return true;
    }

    #region Action Delegation to DialogueActionExecutor (44개 기존 Lua 스크립트 100% 호환 포워딩)

    public int GetGold() => actionExecutor.GetGold();
    public void ConsumeGold(int amount) => actionExecutor.ConsumeGold(amount);
    public void AddGold(int amount) => actionExecutor.AddGold(amount);

    public int GetCardCount() => actionExecutor.GetCardCount();
    public bool HasUpgradableCard() => actionExecutor.HasUpgradableCard();
    public string GetCardNameAt(int index) => actionExecutor.GetCardNameAt(index);
    public void AddCard(string cardName) => actionExecutor.AddCard(cardName);
    public void RemoveCardAt(int index) => actionExecutor.RemoveCardAt(index);

    public int GetRelicCount() => actionExecutor.GetRelicCount();
    public string GetRelicNameAt(int index) => actionExecutor.GetRelicNameAt(index);
    public void RemoveRelicAt(int index) => actionExecutor.RemoveRelicAt(index);
    public void RemoveRelicByName(string relicName) => actionExecutor.RemoveRelicByName(relicName);
    public bool HasRelic(string relicName) => actionExecutor.HasRelic(relicName);

    public int GetCurrentHealth() => actionExecutor.GetCurrentHealth();
    public int GetMaxHealth() => actionExecutor.GetMaxHealth();
    public void HealPlayer(int amount) => actionExecutor.HealPlayer(amount);
    public void DamagePlayer(int amount) => actionExecutor.DamagePlayer(amount);
    public void ModifyMaxHealth(int amount) => actionExecutor.ModifyMaxHealth(amount);
    public void HealWithOverhealToMaxHealth(int healAmount, float overhealRatio) => actionExecutor.HealWithOverhealToMaxHealth(healAmount, overhealRatio);

    public void StartBattle(string battleName) => actionExecutor.StartBattle(battleName);
    public void RevealAllNodes() => actionExecutor.RevealAllNodes();

    public void SpawnReward(string rewardTypeStr, string rarityStr)
    {
        Vector3 spawnPos = ActiveInteractable != null ? ActiveInteractable.transform.position : transform.position;
        actionExecutor.SpawnReward(rewardTypeStr, rarityStr, spawnPos);
    }

    public void OpenEraseCardUI(int count)
    {
        if (UIManager.instance == null)
        {
            return;
        }

        var player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        var cards = (player != null && player.deck != null) ? player.deck.GetCards() : null;
        if (cards == null || cards.Count == 0)
        {
            Debug.LogWarning("[DialogueManager] 제거할 카드가 없어 카드 제거 UI를 열지 않습니다.");
            return;
        }

        PauseDialogue();

        var deckPanel = UIManager.instance.OpenUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, true);
        if (deckPanel == null)
        {
            CancelPausedChoice();
            return;
        }

        int targetCount = Mathf.Clamp(count, 1, cards.Count);
        CardViewMode selectMode = targetCount > 1 ? CardViewMode.MultiSelect : CardViewMode.SingleSelect;
        deckPanel.Open("제거할 카드를 선택하세요", cards, selectMode, targetCount,
            onConfirm: (selectedCards) =>
            {
                if (player != null && player.deck != null && selectedCards != null)
                {
                    for (int i = 0; i < selectedCards.Count; i++)
                    {
                        if (selectedCards[i] != null)
                        {
                            player.deck.RemoveCard(selectedCards[i].runtimeID);
                        }
                    }
                }

                bool willSaveInMarkUsed = _pendingMarkActiveInteractableUsed;
                ResumeDialogue();
                if (!willSaveInMarkUsed &&
                    GameSceneManager.instance != null &&
                    GameSceneManager.instance.isInDungeon &&
                    RunManager.instance != null)
                {
                    RunManager.instance.SaveGame();
                }
            },
            onCancel: () =>
            {
                CancelPausedChoice();
            },
            confirmLabel: "제거 승인");
    }

    public void OpenUpgradeCardUI(bool guaranteeSpecialSlot = false)
    {
        PauseDialogue();
        if (UIManager.instance != null)
        {
            CardUpgradePanel upgradePanel = UIManager.instance.OpenUI<CardUpgradePanel>(UIConstants.PANEL_UPGRADE_CARD_DECK, UILayerType.Normal, true);
            if (upgradePanel != null)
            {
                int stageSeed = RunManager.instance != null &&
                                RunManager.instance.currentExploreNode != null &&
                                RunManager.instance.currentExploreNode.encounterData != null
                    ? RunManager.instance.currentExploreNode.encounterData.stageSeed
                    : 0;

                upgradePanel.ConfigureCallbacks(
                    onUpgradeCompleted: () =>
                    {
                        bool willSaveInMarkUsed = _pendingMarkActiveInteractableUsed;
                        ResumeDialogue();
                        if (!willSaveInMarkUsed &&
                            GameSceneManager.instance != null &&
                            GameSceneManager.instance.isInDungeon &&
                            RunManager.instance != null)
                        {
                            RunManager.instance.SaveGame();
                        }
                    },
                    onCanceled: () =>
                    {
                        CancelPausedChoice();
                    },
                    stageSeed: stageSeed,
                    guaranteeSpecialSlot: guaranteeSpecialSlot);
            }
            else
            {
                CancelPausedChoice();
            }
        }
        else
        {
            CancelPausedChoice();
        }
    }

    public void OverrideNextNode(string nodeID) => luaNextNodeOverride = nodeID;
    public void TriggerEndDialogue() => endDialogueTriggered = true;

    public void OpenShop()
    {
        InteractableObject targetInteractable = ActiveInteractable;
        EndDialogue(markNodeInteractionFinished: false);
        actionExecutor.OpenShop(targetInteractable);
    }

    public void OpenRestore()
    {
        InteractableObject targetInteractable = ActiveInteractable;
        EndDialogue(markNodeInteractionFinished: false);
        actionExecutor.OpenRestore(targetInteractable);
    }

    public void MarkActiveInteractableUsed()
    {
        if (isDialoguePaused)
        {
            _pendingMarkActiveInteractableUsed = true;
            return;
        }

        actionExecutor.MarkActiveInteractableUsed(ActiveInteractable);
    }

    public void OpenChest()
    {
        InteractableObject targetInteractable = ActiveInteractable;
        EndDialogue(markNodeInteractionFinished: false);
        actionExecutor.OpenChest(targetInteractable);
    }

    // 서사 진행도 플래그 및 동적 상태 조건 Lua Choice 풀 API
    public bool GetFlag(string flagId) => actionExecutor.GetFlag(flagId);
    public void SetFlag(string flagId, bool value = true)
    {
        if (actionExecutor.SetFlag(flagId, value))
        {
            _narrativeStateMutatedDuringDialogue = true;
        }
    }
    public int GetFlagInt(string flagId) => actionExecutor.GetFlagInt(flagId);
    public void SetFlagInt(string flagId, int value)
    {
        if (actionExecutor.SetFlagInt(flagId, value))
        {
            _narrativeStateMutatedDuringDialogue = true;
        }
    }
    public int AddFlagInt(string flagId, int delta = 1)
    {
        if (actionExecutor.TryAddFlagInt(flagId, delta, out int nextValue))
        {
            _narrativeStateMutatedDuringDialogue = true;
            return nextValue;
        }
        return 0;
    }
    public bool HasSeenDialogue(string dialogueId) => actionExecutor.HasSeenDialogue(dialogueId);
    public void MarkDialogueSeen(string dialogueId)
    {
        if (actionExecutor.MarkDialogueSeen(dialogueId))
        {
            _narrativeStateMutatedDuringDialogue = true;
        }
    }
    public bool QueryCondition(string queryKey, string targetId = "", string op = "==", string compareValue = "")
        => actionExecutor.QueryCondition(queryKey, targetId, op, compareValue, ActiveInteractable);

    #endregion
}
