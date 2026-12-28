using System;
using System.Collections.Generic;
using System.Linq;
using GameItem.Types;
using Project109.ModContentEditor.Core.Dialogue;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// 부작용 0 정적 다이얼로그 Preview 플레이어 컨트롤러입니다.
    /// 다크 슬레이트 &amp; 골드(#14151A / #7CB7E8 / #DFB456), DialogueUI.IsPlayerSpeaker 기반 좌/우 강조색 바 +
    /// 화자 이니셜 폴백, 타이핑 ON/OFF, 임의 노드 시작, 히스토리 스택 뒤로가기, Lua 가상 전이 안내,
    /// 그리고 [179] 가상 서사 플래그·동적 상태 조건·luaPredicate 토글 및 라우트 시뮬레이터를 제공합니다.
    /// </summary>
    public sealed class DialoguePreviewPlayerController : IDisposable
    {
        private const int TypingIntervalMs = 28; // 약 35 chars/sec

        private readonly ModWorkspaceRepository _repo;
        private readonly VisualElement _root;
        private readonly DialoguePreviewSession _session = new DialoguePreviewSession();
        private readonly DialogueVirtualNarrativeState _virtualState = new DialogueVirtualNarrativeState();

        private ModRecord<DialogueData> _record;
        private DropdownField _entryDropdown;
        private Button _restartBtn;
        private Button _backBtn;
        private Toggle _typingToggle;

        // [179] 가상 서사 상태 & 라우트 시뮬레이터 UI
        private Foldout _routeSimFoldout;
        private VisualElement _routeSimBody;
        private VisualElement _routeSimResultBox;
        private string _selectedSimTargetKey = string.Empty;

        private VisualElement _stageContainer;
        private VisualElement _luaNoticeBox;
        private Label _luaNoticeLabel;
        private VisualElement _leftSlotBox;
        private VisualElement _rightSlotBox;
        private Label _leftEmblemLabel;
        private Label _rightEmblemLabel;
        private Label _leftNameLabel;
        private Label _rightNameLabel;

        private VisualElement _dialogueBox;
        private VisualElement _speakerAccentBar;
        private Label _speakerNameLabel;
        private Label _nodeProgressLabel;
        private Label _bodyTextLabel;
        private Button _advanceBtn;
        private VisualElement _choiceContainer;

        private IVisualElementScheduledItem _typingSchedule;
        private string _fullTypingText = string.Empty;
        private int _visibleCharCount;
        private bool _isTyping;
        private bool _useTypingAnimation = true;
        private string _selectedEntryNodeId = string.Empty;

        public VisualElement Root => _root;
        public DialoguePreviewSession Session => _session;
        public DialogueVirtualNarrativeState VirtualState => _virtualState;

        public event Action<DialoguePreviewSession> OnPreviewStateChanged;
        public event Action<string, string> OnRequestJumpToDialogueAndPreview;

        public DialoguePreviewPlayerController(ModWorkspaceRepository repo = null)
        {
            _repo = repo;
            _root = new VisualElement();
            _root.AddToClassList("mce-dg-preview-root");
            BuildLayout();
        }

        public void Bind(ModRecord<DialogueData> record, string preferredEntryNodeId = null, bool autoStart = false)
        {
            StopTyping();
            _record = record;

            RefreshEntryDropdown(preferredEntryNodeId);
            RebuildRouteSimulatorUI();

            if (record == null || record.Data == null)
            {
                _session.Clear();
                RenderState();
                OnPreviewStateChanged?.Invoke(_session);
                return;
            }

            if (autoStart || !_session.IsActive)
            {
                StartPreview(_selectedEntryNodeId);
            }
            else
            {
                // 데이터 변경 후 기존 시작 노드 유효성 재검증
                StartPreview(_selectedEntryNodeId);
            }
        }

        public void StartFromNode(string nodeId)
        {
            if (_record == null || _record.Data == null) return;
            RefreshEntryDropdown(nodeId);
            StartPreview(_selectedEntryNodeId);
        }

        public void ClearHighlightAndPause()
        {
            StopTyping();
        }

        public void SetTypingAnimationEnabled(bool enabled)
        {
            _useTypingAnimation = enabled;
            if (_typingToggle != null)
            {
                _typingToggle.SetValueWithoutNotify(enabled);
            }
            if (!_useTypingAnimation && _isTyping)
            {
                CompleteTypingImmediately();
            }
        }

        public void Dispose()
        {
            StopTyping();
            _session.Clear();
        }

        private void BuildLayout()
        {
            // 상단 프리뷰 컨트롤 바
            var controls = new VisualElement();
            controls.AddToClassList("mce-section");

            var row1 = new VisualElement();
            row1.AddToClassList("mce-row");

            _entryDropdown = new DropdownField("시작 노드");
            _entryDropdown.style.flexGrow = 1;
            _entryDropdown.RegisterValueChangedCallback(evt =>
            {
                if (string.IsNullOrEmpty(evt.newValue)) return;
                _selectedEntryNodeId = evt.newValue;
                StartPreview(_selectedEntryNodeId);
            });
            row1.Add(_entryDropdown);
            controls.Add(row1);

            var row2 = new VisualElement();
            row2.AddToClassList("mce-row-wrap");

            _restartBtn = new Button(() => StartPreview(_selectedEntryNodeId)) { text = "↻ 처음부터" };
            _restartBtn.style.marginRight = 4;
            row2.Add(_restartBtn);

            _backBtn = new Button(HandleStepBack) { text = "◀ 뒤로가기" };
            _backBtn.style.marginRight = 8;
            row2.Add(_backBtn);

            _typingToggle = new Toggle("타이핑 연출") { value = _useTypingAnimation };
            _typingToggle.RegisterValueChangedCallback(evt => SetTypingAnimationEnabled(evt.newValue));
            row2.Add(_typingToggle);

            controls.Add(row2);
            _root.Add(controls);

            // [179] 서사 가상 플래그·동적 조건 토글 & 라우트 시뮬레이터 (접이식)
            if (_repo != null)
            {
                _routeSimFoldout = new Foldout
                {
                    text = "서사 상태 가상 토글 & 라우트 시뮬레이터 (부작용 0)",
                    value = false
                };
                _routeSimFoldout.AddToClassList("mce-section");
                _routeSimBody = new VisualElement();
                _routeSimFoldout.Add(_routeSimBody);
                _routeSimResultBox = new VisualElement();
                _routeSimResultBox.AddToClassList("mce-range-preview-box");
                _routeSimResultBox.style.display = DisplayStyle.None;
                _routeSimFoldout.Add(_routeSimResultBox);
                _root.Add(_routeSimFoldout);
            }

            // Lua 가상 전이 안내 배지
            _luaNoticeBox = new VisualElement();
            _luaNoticeBox.AddToClassList("mce-dg-lua-notice");
            _luaNoticeBox.style.display = DisplayStyle.None;
            _luaNoticeLabel = new Label();
            _luaNoticeLabel.style.whiteSpace = WhiteSpace.Normal;
            _luaNoticeBox.Add(_luaNoticeLabel);
            _root.Add(_luaNoticeBox);

            // 메인 스테이지 (다크 슬레이트 #14151A)
            var stageScroll = new ScrollView();
            stageScroll.style.flexGrow = 1;

            _stageContainer = new VisualElement();
            _stageContainer.AddToClassList("mce-dg-preview-stage");

            // 좌/우 화자 슬롯 (플레이어 좌 #7CB7E8 / 상대 우 #DFB456)
            var portraitRow = new VisualElement();
            portraitRow.AddToClassList("mce-dg-portrait-row");

            _leftSlotBox = CreatePortraitSlot("플레이어", isPlayer: true, out _leftEmblemLabel, out _leftNameLabel);
            _rightSlotBox = CreatePortraitSlot("상대 화자", isPlayer: false, out _rightEmblemLabel, out _rightNameLabel);

            portraitRow.Add(_leftSlotBox);
            portraitRow.Add(_rightSlotBox);
            _stageContainer.Add(portraitRow);

            // 선택지 컨테이너 (중앙 배치 — DialogueUI 패턴 A 모사)
            _choiceContainer = new VisualElement();
            _choiceContainer.AddToClassList("mce-dg-preview-choices");
            _stageContainer.Add(_choiceContainer);

            // 하단 대화창
            _dialogueBox = new VisualElement();
            _dialogueBox.AddToClassList("mce-dg-preview-box");
            _dialogueBox.RegisterCallback<ClickEvent>(HandleDialogueBoxClicked);

            var speakerHeader = new VisualElement();
            speakerHeader.AddToClassList("mce-dg-preview-speaker-header");

            _speakerAccentBar = new VisualElement();
            _speakerAccentBar.AddToClassList("mce-dg-preview-accent-bar");

            _speakerNameLabel = new Label();
            _speakerNameLabel.AddToClassList("mce-dg-preview-speaker-name");

            _nodeProgressLabel = new Label();
            _nodeProgressLabel.AddToClassList("mce-dg-preview-progress");

            speakerHeader.Add(_speakerAccentBar);
            speakerHeader.Add(_speakerNameLabel);
            speakerHeader.Add(_nodeProgressLabel);
            _dialogueBox.Add(speakerHeader);

            var divider = new VisualElement();
            divider.AddToClassList("mce-dg-preview-divider");
            _dialogueBox.Add(divider);

            _bodyTextLabel = new Label();
            _bodyTextLabel.AddToClassList("mce-dg-preview-body");
            _dialogueBox.Add(_bodyTextLabel);

            var footerRow = new VisualElement();
            footerRow.AddToClassList("mce-dg-preview-footer");

            _advanceBtn = new Button(HandleAdvanceClicked) { text = "다음 ▼" };
            _advanceBtn.AddToClassList("mce-dg-preview-advance-btn");
            footerRow.Add(_advanceBtn);
            _dialogueBox.Add(footerRow);

            _stageContainer.Add(_dialogueBox);
            stageScroll.Add(_stageContainer);
            _root.Add(stageScroll);
        }

        private static VisualElement CreatePortraitSlot(string placeholderName, bool isPlayer, out Label emblemLabel, out Label nameLabel)
        {
            var slot = new VisualElement();
            slot.AddToClassList("mce-dg-portrait-slot");
            slot.AddToClassList(isPlayer ? "mce-dg-portrait-slot--player" : "mce-dg-portrait-slot--opponent");

            var bar = new VisualElement();
            bar.AddToClassList("mce-dg-portrait-bar");
            bar.AddToClassList(isPlayer ? "mce-dg-bar-player" : "mce-dg-bar-opponent");
            slot.Add(bar);

            var emblem = new VisualElement();
            emblem.AddToClassList("mce-dg-portrait-emblem");
            emblem.AddToClassList(isPlayer ? "mce-dg-emblem-player" : "mce-dg-emblem-opponent");

            emblemLabel = new Label(isPlayer ? "P" : "N");
            emblemLabel.AddToClassList("mce-dg-portrait-initial");
            emblem.Add(emblemLabel);
            slot.Add(emblem);

            nameLabel = new Label(placeholderName);
            nameLabel.AddToClassList("mce-dg-portrait-name");
            slot.Add(nameLabel);

            return slot;
        }

        private void RefreshEntryDropdown(string preferredNodeId)
        {
            var nodeIds = new List<string>();
            if (_record != null && _record.Data != null && _record.Data.nodes != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(_record.Data.startNodeID))
                {
                    for (int i = 0; i < _record.Data.nodes.Count; i++)
                    {
                        DialogueNode n = _record.Data.nodes[i];
                        if (n != null && string.Equals(n.nodeID, _record.Data.startNodeID, StringComparison.Ordinal))
                        {
                            if (seen.Add(n.nodeID)) nodeIds.Add(n.nodeID);
                            break;
                        }
                    }
                }

                for (int i = 0; i < _record.Data.nodes.Count; i++)
                {
                    DialogueNode n = _record.Data.nodes[i];
                    if (n != null && !string.IsNullOrWhiteSpace(n.nodeID) && seen.Add(n.nodeID))
                    {
                        nodeIds.Add(n.nodeID);
                    }
                }
            }

            if (nodeIds.Count == 0)
            {
                _selectedEntryNodeId = string.Empty;
                _entryDropdown.choices = new List<string> { "(노드 없음)" };
                _entryDropdown.SetValueWithoutNotify("(노드 없음)");
                _entryDropdown.SetEnabled(false);
                return;
            }

            _entryDropdown.SetEnabled(true);
            _entryDropdown.choices = nodeIds;

            if (!string.IsNullOrWhiteSpace(preferredNodeId) && nodeIds.Contains(preferredNodeId))
            {
                _selectedEntryNodeId = preferredNodeId;
            }
            else if (!string.IsNullOrWhiteSpace(_selectedEntryNodeId) && nodeIds.Contains(_selectedEntryNodeId))
            {
                // 기존 선택 유지
            }
            else
            {
                _selectedEntryNodeId = nodeIds[0];
            }

            _entryDropdown.SetValueWithoutNotify(_selectedEntryNodeId);
        }

        private void StartPreview(string entryNodeId)
        {
            StopTyping();
            if (_record == null || _record.Data == null)
            {
                _session.Clear();
            }
            else
            {
                _session.Start(_record.Data, entryNodeId);
            }

            RenderState(animateLine: true);
            OnPreviewStateChanged?.Invoke(_session);
        }

        private void HandleDialogueBoxClicked(ClickEvent evt)
        {
            if (evt != null && evt.target is VisualElement targetVe && _advanceBtn != null &&
                (ReferenceEquals(targetVe, _advanceBtn) || _advanceBtn.Contains(targetVe)))
            {
                return;
            }

            if (!_session.IsActive || _session.IsEnded || _session.IsChoiceMode) return;
            HandleAdvanceClicked();
        }

        private void HandleAdvanceClicked()
        {
            if (!_session.IsActive || _session.IsEnded) return;

            if (_isTyping)
            {
                CompleteTypingImmediately();
                return;
            }

            if (!_session.IsChoiceMode && _session.AdvanceLine())
            {
                RenderState(animateLine: !_session.IsChoiceMode);
                OnPreviewStateChanged?.Invoke(_session);
            }
        }

        private void HandleChoiceClicked(int choiceIndex)
        {
            if (!_session.IsActive || _session.IsEnded) return;

            StopTyping();
            if (_session.SelectChoice(choiceIndex))
            {
                RenderState(animateLine: !_session.IsEnded && !_session.IsChoiceMode);
                OnPreviewStateChanged?.Invoke(_session);
            }
        }

        private void HandleStepBack()
        {
            if (!_session.CanStepBack) return;

            StopTyping();
            if (_session.StepBack())
            {
                RenderState(animateLine: false);
                OnPreviewStateChanged?.Invoke(_session);
            }
        }

        private void RenderState(bool animateLine = false)
        {
            _backBtn.SetEnabled(_session.CanStepBack);
            _restartBtn.SetEnabled(_record != null && _record.Data != null && !string.IsNullOrEmpty(_selectedEntryNodeId));

            // Lua 가상 전이 안내 배지
            if (_session.IsActive && _session.LastTransitionUsedLua)
            {
                _luaNoticeBox.style.display = DisplayStyle.Flex;
                _luaNoticeLabel.text = $"⚠ 동적 분기 미실행 — Lua('{_session.LastLuaScriptName}')를 실행하지 않고 nextNodeID로 가상 전이했습니다.";
            }
            else
            {
                _luaNoticeBox.style.display = DisplayStyle.None;
            }

            _choiceContainer.Clear();

            if (!_session.IsActive || _record == null || _record.Data == null)
            {
                UpdateSpeakerVisuals(string.Empty);
                _nodeProgressLabel.text = string.Empty;
                _bodyTextLabel.text = "프리뷰할 다이얼로그가 없습니다.";
                _advanceBtn.style.display = DisplayStyle.None;
                _dialogueBox.RemoveFromClassList("mce-dg-preview-box--dimmed");
                return;
            }

            if (_session.IsEnded)
            {
                if (_session.CurrentNode == null)
                {
                    UpdateSpeakerVisuals(string.Empty);
                    _bodyTextLabel.text = "시작 노드를 찾을 수 없어 대화가 즉시 종료되었습니다.";
                }

                _dialogueBox.RemoveFromClassList("mce-dg-preview-box--dimmed");
                _nodeProgressLabel.text = "[END]";
                _advanceBtn.style.display = DisplayStyle.None;

                var endBanner = new VisualElement();
                endBanner.AddToClassList("mce-dg-preview-end-banner");

                var endTitle = new Label("대화가 종료되었습니다.");
                endTitle.AddToClassList("mce-section-header");
                endBanner.Add(endTitle);

                var btnRow = new VisualElement();
                btnRow.AddToClassList("mce-row");
                var restartAgainBtn = new Button(() => StartPreview(_selectedEntryNodeId)) { text = "↻ 처음부터 다시 테스트" };
                restartAgainBtn.AddToClassList("mce-primary-btn");
                btnRow.Add(restartAgainBtn);

                if (_session.CanStepBack)
                {
                    var undoEndBtn = new Button(HandleStepBack) { text = "◀ 직전 선택으로 돌아가기" };
                    undoEndBtn.style.marginLeft = 6;
                    btnRow.Add(undoEndBtn);
                }

                endBanner.Add(btnRow);
                _choiceContainer.Add(endBanner);
                return;
            }

            DialogueNode node = _session.CurrentNode;
            if (node == null) return;

            UpdateSpeakerVisuals(node.speakerName);

            int totalLines = _session.TotalLineCount;
            string lineCounter = totalLines > 0
                ? $"[{node.nodeID}]  {Math.Min(_session.CurrentLineIndex + 1, totalLines)} / {totalLines}"
                : $"[{node.nodeID}]  (대사 없음)";
            _nodeProgressLabel.text = lineCounter;

            string lineText = _session.CurrentLineText;
            if (animateLine && _useTypingAnimation && !string.IsNullOrEmpty(lineText))
            {
                StartTyping(lineText);
            }
            else
            {
                StopTyping();
                _bodyTextLabel.text = string.IsNullOrEmpty(lineText) ? "(대사 없음)" : lineText;
            }

            if (_session.IsChoiceMode)
            {
                _dialogueBox.AddToClassList("mce-dg-preview-box--dimmed");
                _advanceBtn.style.display = DisplayStyle.None;
                RenderChoices(node);
            }
            else
            {
                _dialogueBox.RemoveFromClassList("mce-dg-preview-box--dimmed");
                _advanceBtn.style.display = DisplayStyle.Flex;
            }
        }

        private void RenderChoices(DialogueNode node)
        {
            _choiceContainer.Clear();
            List<ChoiceData> choices = node.choices;

            if (choices == null || choices.Count == 0)
            {
                var closeBtn = new Button(() => HandleChoiceClicked(0)) { text = "대화를 끝마친다.  [END]" };
                closeBtn.AddToClassList("mce-dg-preview-choice-btn");
                _choiceContainer.Add(closeBtn);
                return;
            }

            for (int i = 0; i < choices.Count; i++)
            {
                int idx = i;
                ChoiceData ch = choices[idx];
                if (ch == null) continue;

                var btn = new Button(() => HandleChoiceClicked(idx));
                btn.AddToClassList("mce-dg-preview-choice-btn");

                var row = new VisualElement();
                row.AddToClassList("mce-dg-preview-choice-row");

                string desc = string.IsNullOrWhiteSpace(ch.description) ? $"(선택지 {idx + 1})" : ch.description.Trim();
                var textLabel = new Label($"{idx + 1}. {desc}");
                textLabel.AddToClassList("mce-dg-preview-choice-text");
                row.Add(textLabel);

                if (!string.IsNullOrWhiteSpace(ch.luaScript))
                {
                    var luaBadge = new Label($"Lua: {ch.luaScript.Trim()}");
                    luaBadge.AddToClassList("mce-dg-badge");
                    luaBadge.AddToClassList("mce-dg-badge-lua");
                    row.Add(luaBadge);
                }

                bool isEnd = string.IsNullOrEmpty(ch.nextNodeID) ||
                             string.Equals(ch.nextNodeID, ModContentValidator.LegacyEndDialogueToken, StringComparison.Ordinal);
                var targetBadge = new Label(isEnd ? "END" : $"→ {ch.nextNodeID}");
                targetBadge.AddToClassList("mce-dg-badge");
                targetBadge.AddToClassList(isEnd ? "mce-dg-badge-end" : "mce-dg-badge-start");
                row.Add(targetBadge);

                btn.Add(row);
                _choiceContainer.Add(btn);
            }
        }

        private void UpdateSpeakerVisuals(string speakerName)
        {
            string trimmed = string.IsNullOrWhiteSpace(speakerName) ? string.Empty : speakerName.Trim();
            bool hasSpeaker = !string.IsNullOrEmpty(trimmed);
            bool isPlayer = DialogueUI.IsPlayerSpeaker(trimmed);

            _speakerNameLabel.text = hasSpeaker ? trimmed : "(나레이션)";
            _speakerAccentBar.EnableInClassList("mce-dg-bar-player", hasSpeaker && isPlayer);
            _speakerAccentBar.EnableInClassList("mce-dg-bar-opponent", !hasSpeaker || !isPlayer);

            if (!hasSpeaker)
            {
                _leftSlotBox.EnableInClassList("mce-dg-portrait-slot--active", false);
                _rightSlotBox.EnableInClassList("mce-dg-portrait-slot--active", false);
                return;
            }

            string initial = ExtractSpeakerInitial(trimmed);
            if (isPlayer)
            {
                _leftNameLabel.text = trimmed;
                _leftEmblemLabel.text = initial;
                _leftSlotBox.EnableInClassList("mce-dg-portrait-slot--active", true);
                _rightSlotBox.EnableInClassList("mce-dg-portrait-slot--active", false);
            }
            else
            {
                _rightNameLabel.text = trimmed;
                _rightEmblemLabel.text = initial;
                _rightSlotBox.EnableInClassList("mce-dg-portrait-slot--active", true);
                _leftSlotBox.EnableInClassList("mce-dg-portrait-slot--active", false);
            }
        }

        private static string ExtractSpeakerInitial(string speakerName)
        {
            if (string.IsNullOrWhiteSpace(speakerName)) return "?";
            string trimmed = speakerName.Trim();
            return trimmed.Substring(0, 1).ToUpperInvariant();
        }

        private void StartTyping(string text)
        {
            StopTyping();
            _fullTypingText = text ?? string.Empty;
            _visibleCharCount = 0;
            _isTyping = true;
            _bodyTextLabel.text = string.Empty;

            _typingSchedule = _root.schedule.Execute(() =>
            {
                if (!_isTyping) return;
                _visibleCharCount++;
                if (_visibleCharCount >= _fullTypingText.Length)
                {
                    CompleteTypingImmediately();
                }
                else
                {
                    _bodyTextLabel.text = _fullTypingText.Substring(0, _visibleCharCount);
                }
            }).Every(TypingIntervalMs);
        }

        private void CompleteTypingImmediately()
        {
            StopTyping();
            _bodyTextLabel.text = _fullTypingText;
        }

        private void StopTyping()
        {
            _isTyping = false;
            if (_typingSchedule != null)
            {
                _typingSchedule.Pause();
                _typingSchedule = null;
            }
        }

        private void RebuildRouteSimulatorUI()
        {
            if (_repo == null || _routeSimBody == null) return;
            _routeSimBody.Clear();

            string modId = _record != null ? _record.ModId : _repo.ActiveModId;
            List<string> targetKeys = _repo.CollectKnownRouteTargetKeys(modId);
            Dictionary<string, DialogueRouteData> mergedRoutes = _repo.GetMergedDialogueRoutesUpToMod(modId);
            Dictionary<string, NarrativeFlagData> mergedFlags = _repo.GetMergedNarrativeFlagsUpToMod(modId);

            // 현재 열린 대화 ID를 참조하는 라우트가 있으면 해당 targetKey를 기본 선택
            if (string.IsNullOrEmpty(_selectedSimTargetKey) && _record?.Data != null)
            {
                foreach (DialogueRouteData r in mergedRoutes.Values)
                {
                    if (r != null && string.Equals(r.dialogueID, _record.Data.dialogueID, StringComparison.Ordinal) &&
                        !string.IsNullOrWhiteSpace(r.targetKey))
                    {
                        _selectedSimTargetKey = r.targetKey.Trim();
                        break;
                    }
                }
            }

            if (targetKeys.Count == 0) targetKeys.Add("Hideout_Ascetic");
            if (string.IsNullOrEmpty(_selectedSimTargetKey) || !targetKeys.Contains(_selectedSimTargetKey))
            {
                _selectedSimTargetKey = targetKeys[0];
            }

            // 1. 대상 키 선택 & 실행 버튼
            var targetRow = new VisualElement();
            targetRow.AddToClassList("mce-row-wrap");

            var targetDrop = new DropdownField("대상 키", targetKeys, Math.Max(0, targetKeys.IndexOf(_selectedSimTargetKey)));
            targetDrop.style.flexGrow = 1;
            targetDrop.RegisterValueChangedCallback(evt =>
            {
                _selectedSimTargetKey = evt.newValue ?? string.Empty;
                RunRouteSimulation();
            });
            targetRow.Add(targetDrop);

            var simBtn = new Button(RunRouteSimulation) { text = "라우트 평가" };
            simBtn.AddToClassList("mce-primary-btn");
            simBtn.style.marginLeft = 4;
            targetRow.Add(simBtn);

            var resetBtn = new Button(() =>
            {
                _virtualState.Reset();
                RebuildRouteSimulatorUI();
                RunRouteSimulation();
            }) { text = "상태 초기화" };
            resetBtn.style.marginLeft = 4;
            targetRow.Add(resetBtn);
            _routeSimBody.Add(targetRow);

            // 2. 동적 상태 조건(Live Query 8종) 가상 토글
            var dynHeader = new Label("동적 상태 조건 (Live Query 8종)");
            dynHeader.AddToClassList("mce-muted");
            dynHeader.style.marginTop = 4;
            _routeSimBody.Add(dynHeader);

            var boolRow = new VisualElement();
            boolRow.AddToClassList("mce-row-wrap");

            var usedToggle = new Toggle("isUsed (소모됨)") { value = _virtualState.IsInteractableUsed };
            usedToggle.style.marginRight = 10;
            usedToggle.RegisterValueChangedCallback(evt =>
            {
                _virtualState.IsInteractableUsed = evt.newValue;
                RunRouteSimulation();
            });
            boolRow.Add(usedToggle);

            var dungeonToggle = new Toggle("isInDungeon") { value = _virtualState.IsInDungeon };
            dungeonToggle.RegisterValueChangedCallback(evt =>
            {
                _virtualState.IsInDungeon = evt.newValue;
                RunRouteSimulation();
            });
            boolRow.Add(dungeonToggle);
            _routeSimBody.Add(boolRow);

            var numRow = new VisualElement();
            numRow.AddToClassList("mce-row-wrap");

            var goldField = new IntegerField("gold") { value = _virtualState.Gold };
            goldField.style.width = 110;
            goldField.style.marginRight = 6;
            goldField.RegisterValueChangedCallback(evt =>
            {
                _virtualState.Gold = evt.newValue;
                RunRouteSimulation();
            });
            numRow.Add(goldField);

            var floorField = new IntegerField("floor") { value = _virtualState.Floor };
            floorField.style.width = 100;
            floorField.style.marginRight = 6;
            floorField.RegisterValueChangedCallback(evt =>
            {
                _virtualState.Floor = evt.newValue;
                RunRouteSimulation();
            });
            numRow.Add(floorField);

            var hpField = new FloatField("hpRatio") { value = _virtualState.HpRatio };
            hpField.style.width = 115;
            hpField.RegisterValueChangedCallback(evt =>
            {
                _virtualState.HpRatio = Mathf.Clamp01(evt.newValue);
                RunRouteSimulation();
            });
            numRow.Add(hpField);
            _routeSimBody.Add(numRow);

            var weaponChoices = _repo != null
                ? _repo.GetMergedWeaponClassesUpToMod(_repo.ActiveModId)
                : new List<string>(WeaponClassRegistry.GetAllNames());
            if (!string.IsNullOrEmpty(_virtualState.WeaponClass) &&
                !weaponChoices.Exists(c => string.Equals(c, _virtualState.WeaponClass, StringComparison.OrdinalIgnoreCase)))
            {
                weaponChoices.Add(_virtualState.WeaponClass);
            }
            int weaponIdx = Math.Max(0, weaponChoices.FindIndex(c => string.Equals(c, _virtualState.WeaponClass, StringComparison.OrdinalIgnoreCase)));
            var weaponDrop = new DropdownField("weaponClass", weaponChoices, weaponIdx);
            weaponDrop.RegisterValueChangedCallback(evt =>
            {
                _virtualState.WeaponClass = evt.newValue ?? "Sword";
                RunRouteSimulation();
            });
            _routeSimBody.Add(weaponDrop);

            var relicsField = new TextField("hasRelic (쉼표 구분)")
            {
                value = string.Join(", ", _virtualState.OwnedRelics)
            };
            relicsField.RegisterValueChangedCallback(evt =>
            {
                _virtualState.OwnedRelics.Clear();
                foreach (string token in (evt.newValue ?? string.Empty).Split(','))
                {
                    string t = token.Trim();
                    if (!string.IsNullOrEmpty(t)) _virtualState.OwnedRelics.Add(t);
                }
                RunRouteSimulation();
            });
            _routeSimBody.Add(relicsField);

            var cardsField = new TextField("hasCard (쉼표 구분)")
            {
                value = string.Join(", ", _virtualState.OwnedCards)
            };
            cardsField.RegisterValueChangedCallback(evt =>
            {
                _virtualState.OwnedCards.Clear();
                foreach (string token in (evt.newValue ?? string.Empty).Split(','))
                {
                    string t = token.Trim();
                    if (!string.IsNullOrEmpty(t)) _virtualState.OwnedCards.Add(t);
                }
                RunRouteSimulation();
            });
            _routeSimBody.Add(cardsField);

            // 3. 저장형 플래그 가상 토글 (등록된 NarrativeFlags 기준)
            if (mergedFlags.Count > 0)
            {
                var flagHeader = new Label($"저장형 서사 플래그 ({mergedFlags.Count}종)");
                flagHeader.AddToClassList("mce-muted");
                flagHeader.style.marginTop = 4;
                _routeSimBody.Add(flagHeader);

                foreach (NarrativeFlagData flagDef in mergedFlags.Values.OrderBy(f => f.flagId, StringComparer.Ordinal))
                {
                    if (flagDef == null || string.IsNullOrWhiteSpace(flagDef.flagId)) continue;
                    string fid = flagDef.flagId;

                    if (flagDef.valueType == NarrativeFlagValueType.Int)
                    {
                        int curVal = _virtualState.Flags.GetIntFlag(fid, flagDef.defaultIntValue);
                        var intField = new IntegerField(fid) { value = curVal };
                        intField.RegisterValueChangedCallback(evt =>
                        {
                            _virtualState.Flags.SetIntFlag(fid, evt.newValue);
                            RunRouteSimulation();
                        });
                        _routeSimBody.Add(intField);
                    }
                    else
                    {
                        bool curVal = _virtualState.Flags.GetBoolFlag(fid, flagDef.defaultBoolValue);
                        var boolToggle = new Toggle(fid) { value = curVal };
                        boolToggle.RegisterValueChangedCallback(evt =>
                        {
                            _virtualState.Flags.SetBoolFlag(fid, evt.newValue);
                            RunRouteSimulation();
                        });
                        _routeSimBody.Add(boolToggle);
                    }
                }
            }

            // 4. 현재 대화 열람 이력 토글
            if (_record?.Data != null && !string.IsNullOrWhiteSpace(_record.Data.dialogueID))
            {
                string curDlgId = _record.Data.dialogueID;
                var seenToggle = new Toggle($"이미 열람함 (seen: {curDlgId})")
                {
                    value = _virtualState.Flags.HasSeenDialogue(curDlgId)
                };
                seenToggle.style.marginTop = 4;
                seenToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue) _virtualState.Flags.MarkDialogueSeen(curDlgId);
                    else _virtualState.Flags.UnmarkDialogueSeen(curDlgId);
                    RunRouteSimulation();
                });
                _routeSimBody.Add(seenToggle);
            }

            // 5. luaPredicate 가상 우회 토글 (부작용 0 — 실제 Lua 미실행)
            var predNames = mergedRoutes.Values
                .Where(r => r != null && !string.IsNullOrWhiteSpace(r.luaPredicate))
                .Select(r => ModContentValidator.NormalizeChoiceLuaScriptName(r.luaPredicate))
                .Where(n => !string.IsNullOrEmpty(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (predNames.Count > 0)
            {
                var predHeader = new Label("luaPredicate 가상 토글 (Lua 미실행 우회)");
                predHeader.AddToClassList("mce-muted");
                predHeader.style.marginTop = 4;
                _routeSimBody.Add(predHeader);

                for (int i = 0; i < predNames.Count; i++)
                {
                    string pname = predNames[i];
                    var pToggle = new Toggle($"Lua: {pname}") { value = _virtualState.GetLuaPredicateToggle(pname) };
                    pToggle.RegisterValueChangedCallback(evt =>
                    {
                        _virtualState.SetLuaPredicateToggle(pname, evt.newValue);
                        RunRouteSimulation();
                    });
                    _routeSimBody.Add(pToggle);
                }
            }
        }

        private void RunRouteSimulation()
        {
            if (_repo == null || _routeSimResultBox == null) return;

            string modId = _record != null ? _record.ModId : _repo.ActiveModId;
            Dictionary<string, DialogueRouteData> mergedRoutes = _repo.GetMergedDialogueRoutesUpToMod(modId);
            Dictionary<string, NarrativeFlagData> mergedFlags = _repo.GetMergedNarrativeFlagsUpToMod(modId);

            string fallbackDlg = _record?.Data != null ? _record.Data.dialogueID : string.Empty;
            var traces = new List<DialogueRouteCandidateTrace>();

            DialogueRouteResolution res = _virtualState.SimulateRoute(
                _selectedSimTargetKey,
                mergedRoutes.Values,
                mergedFlags,
                fallbackDialogueId: fallbackDlg,
                outTraces: traces);

            _routeSimResultBox.Clear();
            _routeSimResultBox.style.display = DisplayStyle.Flex;

            var header = new Label(res.Matched
                ? (res.IsFallback
                    ? $"[폴백] {res.DialogueId} (노드: {(string.IsNullOrEmpty(res.OverrideStartNodeId) ? "START" : res.OverrideStartNodeId)})"
                    : $"[매칭: {res.RouteId}] → {res.DialogueId} (노드: {(string.IsNullOrEmpty(res.OverrideStartNodeId) ? "START" : res.OverrideStartNodeId)})")
                : "[매칭 없음]");
            header.AddToClassList("mce-range-preview-header");
            _routeSimResultBox.Add(header);

            if (res.Matched && !string.IsNullOrEmpty(res.DialogueId))
            {
                var jumpBtn = new Button(() =>
                {
                    if (_record?.Data != null && string.Equals(_record.Data.dialogueID, res.DialogueId, StringComparison.Ordinal))
                    {
                        StartFromNode(string.IsNullOrEmpty(res.OverrideStartNodeId) ? _record.Data.startNodeID : res.OverrideStartNodeId);
                    }
                    else
                    {
                        OnRequestJumpToDialogueAndPreview?.Invoke(res.DialogueId, res.OverrideStartNodeId);
                    }
                }) { text = "▶ 이 결과로 프리뷰 시작" };
                jumpBtn.AddToClassList("mce-primary-btn");
                jumpBtn.style.marginTop = 4;
                jumpBtn.style.marginBottom = 4;
                _routeSimResultBox.Add(jumpBtn);
            }

            if (traces.Count == 0)
            {
                var noRoute = new Label($"targetKey '{_selectedSimTargetKey}'에 등록된 DialogueRoute가 없습니다.");
                noRoute.AddToClassList("mce-muted");
                _routeSimResultBox.Add(noRoute);
            }
            else
            {
                for (int i = 0; i < traces.Count; i++)
                {
                    DialogueRouteCandidateTrace tr = traces[i];
                    string mark = tr.IsMatched ? "✔" : "✖";
                    var line = new Label($"{mark} [P:{tr.Route.priority}] {tr.Route.routeId} → {tr.Route.dialogueID} : {tr.Reason}");
                    line.AddToClassList("mce-range-preview-body");
                    line.style.fontSize = 10;
                    _routeSimResultBox.Add(line);
                }
            }
        }
    }
}
