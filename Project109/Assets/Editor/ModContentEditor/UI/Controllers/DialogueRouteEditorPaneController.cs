using System;
using System.Collections.Generic;
using System.Linq;
using GameItem.Types;
using Project109.ModContentEditor.Core.Preview;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.UI.Controls;
using UnityEditorInternal;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// YAML/DialogueRoutes/*.yaml 대화 라우트 편집기 컨트롤러입니다.
    /// 우선순위(높은 숫자 우선), 대상 targetKey, (dialogueID, overrideStartNodeID),
    /// 저장형 플래그·동적 상태 조건(NarrativeConditionRegistry 메타데이터 기반) 빌더,
    /// 선택적 luaPredicate 탈출구, 완료 시 플래그 변이(onCompleteSetFlags)를 편집합니다.
    /// </summary>
    public sealed class DialogueRouteEditorPaneController
    {
        private readonly ModWorkspaceRepository _repo;
        private readonly ModLuaStaticLinter _luaLinter;
        private readonly VisualElement _root;
        private ModRecord<DialogueRouteData> _record;
        private InlineLuaEditorElement _inlineLuaEditor;
        private Foldout _inlineLuaFoldout;

        public VisualElement Root => _root;

        public event Action OnDataModified;
        public event Action OnLuaBufferChanged;
        public event Action OnRequestCreateOverride;
        public event Action OnRequestRevertOverride;
        public event Action<string> OnJumpToDialogueRequested;
        public event Action<string> OnStatusNotification;

        public DialogueRouteEditorPaneController(ModWorkspaceRepository repo, ModLuaStaticLinter luaLinter = null)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _luaLinter = luaLinter ?? new ModLuaStaticLinter(_repo);
            _root = new VisualElement();
        }

        public bool HasUnsavedLuaChanges => _inlineLuaEditor != null && _inlineLuaEditor.HasUnsavedChanges;

        public bool TryGetUnsavedLuaBuffer(string path, out string text)
        {
            text = null;
            return _inlineLuaEditor != null && _inlineLuaEditor.TryGetUnsavedBuffer(path, out text);
        }

        public bool TrySaveDirtyLua(out string errorMessage)
        {
            errorMessage = null;
            if (_inlineLuaEditor == null || !_inlineLuaEditor.HasUnsavedChanges) return true;
            return _inlineLuaEditor.TrySave(out errorMessage);
        }

        public bool CheckExternalLuaModification()
        {
            return _inlineLuaEditor != null && _inlineLuaEditor.CheckExternalModification();
        }

        public void Bind(ModRecord<DialogueRouteData> record)
        {
            _record = record;
            Rebuild();
        }

        public void FocusField(string fieldKey)
        {
            if (string.IsNullOrEmpty(fieldKey)) return;

            int? targetLine = InlineLuaEditorElement.TryExtractLineNumber(fieldKey);
            string baseKey = InlineLuaEditorElement.StripLineSuffix(fieldKey);
            if (baseKey.StartsWith("luaPredicate", StringComparison.OrdinalIgnoreCase))
            {
                if (_inlineLuaFoldout != null) _inlineLuaFoldout.value = true;
                _inlineLuaEditor?.FocusLine(targetLine ?? 1);
            }
        }

        private void Rebuild()
        {
            _root.Clear();
            _inlineLuaEditor = null;
            _inlineLuaFoldout = null;
            if (_record == null || _record.Data == null)
            {
                var empty = new Label("편집할 대화 라우트를 선택하세요.");
                empty.AddToClassList("mce-empty-state");
                _root.Add(empty);
                return;
            }

            DialogueRouteData route = _record.Data;
            if (route.conditions == null) route.conditions = new List<NarrativeConditionData>();
            if (route.onCompleteSetFlags == null) route.onCompleteSetFlags = new List<NarrativeFlagMutationData>();

            bool isReadOnly = _record.IsReadOnlyFromLowerLayer;
            string modId = _record.ModId;

            Dictionary<string, DialogueData> mergedDialogues = _repo.GetMergedDialoguesUpToMod(modId);
            Dictionary<string, NarrativeFlagData> mergedFlags = _repo.GetMergedNarrativeFlagsUpToMod(modId);
            List<string> knownTargetKeys = _repo.CollectKnownRouteTargetKeys(modId);
            List<string> dialogueIds = mergedDialogues.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            List<string> flagIds = mergedFlags.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            List<string> relicIds = _repo.GetMergedRelicIdsUpToMod(modId).OrderBy(k => k, StringComparer.Ordinal).ToList();
            List<string> cardIds = _repo.GetMergedCardIdsUpToMod(modId).OrderBy(k => k, StringComparer.Ordinal).ToList();
            List<string> weaponClasses = Enum.GetNames(typeof(WeaponClass)).ToList();

            // 1. 헤더 섹션
            var headerSection = new VisualElement();
            headerSection.AddToClassList("mce-section");

            var titleRow = new VisualElement();
            titleRow.AddToClassList("mce-row-wrap");

            var idLabel = new Label(route.routeId ?? string.Empty);
            idLabel.AddToClassList("mce-toolbar-title");
            titleRow.Add(idLabel);

            var badge = new Label(_record.OverrideMetadata.GetBadgeText());
            badge.AddToClassList("mce-badge");
            badge.AddToClassList(GetSourceBadgeClass(_record.OverrideMetadata.State));
            titleRow.Add(badge);

            var prioBadge = new Label($"우선순위 {route.priority}");
            prioBadge.AddToClassList("mce-badge");
            prioBadge.AddToClassList("mce-badge-info");
            titleRow.Add(prioBadge);

            if (isReadOnly)
            {
                var overrideBtn = new Button(() => OnRequestCreateOverride?.Invoke()) { text = "이 모드에서 오버라이드 생성" };
                overrideBtn.AddToClassList("mce-primary-btn");
                overrideBtn.style.marginLeft = 8;
                titleRow.Add(overrideBtn);
            }
            else if (_record.OverrideMetadata.State == ModOverrideState.Override)
            {
                var revertBtn = new Button(() => OnRequestRevertOverride?.Invoke()) { text = "오버라이드 원복" };
                revertBtn.AddToClassList("mce-danger-btn");
                revertBtn.style.marginLeft = 8;
                titleRow.Add(revertBtn);
            }

            headerSection.Add(titleRow);
            var hint = new Label("우선순위 정렬: 높은 숫자 우선(예: 100 > 50 > 0) → 동률 시 후순위 모드 → dialogueID 오름차순");
            hint.AddToClassList("mce-muted");
            headerSection.Add(hint);
            _root.Add(headerSection);

            // 2. 라우팅 대상 및 기본 설정
            var basicSection = new VisualElement();
            basicSection.AddToClassList("mce-section");
            var basicHeader = new Label("라우팅 대상 및 진입점");
            basicHeader.AddToClassList("mce-section-header");
            basicSection.Add(basicHeader);

            var routeIdField = new TextField("routeId") { value = route.routeId ?? string.Empty };
            routeIdField.SetEnabled(false);
            routeIdField.AddToClassList("mce-readonly-id");
            basicSection.Add(routeIdField);

            // targetKey 입력 + 빠른 선택 드롭다운
            var targetRow = new VisualElement();
            targetRow.AddToClassList("mce-row");

            var targetKeyField = new TextField("대상 키 (targetKey)") { value = route.targetKey ?? string.Empty };
            targetKeyField.style.flexGrow = 1;
            targetKeyField.SetEnabled(!isReadOnly);
            targetKeyField.RegisterValueChangedCallback(evt =>
            {
                route.targetKey = evt.newValue ?? string.Empty;
                OnDataModified?.Invoke();
            });
            targetRow.Add(targetKeyField);

            if (knownTargetKeys.Count > 0)
            {
                var quickTargets = new List<string> { "(빠른 선택)" };
                quickTargets.AddRange(knownTargetKeys);
                var quickDrop = new DropdownField(quickTargets, 0);
                quickDrop.style.width = 160;
                quickDrop.style.marginLeft = 4;
                quickDrop.SetEnabled(!isReadOnly);
                quickDrop.RegisterValueChangedCallback(evt =>
                {
                    if (quickDrop.index > 0)
                    {
                        route.targetKey = evt.newValue;
                        targetKeyField.SetValueWithoutNotify(route.targetKey);
                        quickDrop.SetValueWithoutNotify(quickTargets[0]);
                        OnDataModified?.Invoke();
                    }
                });
                targetRow.Add(quickDrop);
            }
            basicSection.Add(targetRow);

            // dialogueID 드롭다운 + 열기 버튼
            var dlgRow = new VisualElement();
            dlgRow.AddToClassList("mce-row");

            var dlgChoices = new List<string>(dialogueIds);
            string curDlg = route.dialogueID ?? string.Empty;
            if (!string.IsNullOrEmpty(curDlg) && !dlgChoices.Contains(curDlg))
            {
                dlgChoices.Insert(0, curDlg);
            }
            if (dlgChoices.Count == 0) dlgChoices.Add(string.Empty);

            var dlgDropdown = new DropdownField("대화 ID (dialogueID)", dlgChoices, Math.Max(0, dlgChoices.IndexOf(curDlg)));
            dlgDropdown.style.flexGrow = 1;
            dlgDropdown.SetEnabled(!isReadOnly);
            dlgDropdown.RegisterValueChangedCallback(evt =>
            {
                route.dialogueID = evt.newValue ?? string.Empty;
                OnDataModified?.Invoke();
                Rebuild();
            });
            dlgRow.Add(dlgDropdown);

            var jumpDlgBtn = new Button(() =>
            {
                if (!string.IsNullOrWhiteSpace(route.dialogueID))
                {
                    OnJumpToDialogueRequested?.Invoke(route.dialogueID.Trim());
                }
            }) { text = "대화 열기" };
            jumpDlgBtn.style.marginLeft = 4;
            jumpDlgBtn.SetEnabled(!string.IsNullOrWhiteSpace(route.dialogueID));
            dlgRow.Add(jumpDlgBtn);
            basicSection.Add(dlgRow);

            // overrideStartNodeID 드롭다운 (대상 대화 노드 목록 기반)
            var nodeChoices = new List<string> { "(기본 startNodeID 사용)" };
            if (!string.IsNullOrWhiteSpace(route.dialogueID) &&
                mergedDialogues.TryGetValue(route.dialogueID.Trim(), out DialogueData targetDlg) &&
                targetDlg?.nodes != null)
            {
                for (int i = 0; i < targetDlg.nodes.Count; i++)
                {
                    string nid = targetDlg.nodes[i]?.nodeID;
                    if (!string.IsNullOrWhiteSpace(nid) && !nodeChoices.Contains(nid))
                    {
                        nodeChoices.Add(nid);
                    }
                }
            }
            string curOverride = route.overrideStartNodeID ?? string.Empty;
            if (!string.IsNullOrEmpty(curOverride) && !nodeChoices.Contains(curOverride))
            {
                nodeChoices.Add(curOverride);
            }
            int overrideIdx = string.IsNullOrEmpty(curOverride) ? 0 : Math.Max(0, nodeChoices.IndexOf(curOverride));
            var overrideNodeDrop = new DropdownField("시작 노드 덮어쓰기", nodeChoices, overrideIdx);
            overrideNodeDrop.SetEnabled(!isReadOnly);
            overrideNodeDrop.RegisterValueChangedCallback(evt =>
            {
                route.overrideStartNodeID = overrideNodeDrop.index == 0 ? string.Empty : (evt.newValue ?? string.Empty);
                OnDataModified?.Invoke();
            });
            basicSection.Add(overrideNodeDrop);

            var priorityField = new IntegerField("우선순위 (priority, 높을수록 우선)") { value = route.priority };
            priorityField.SetEnabled(!isReadOnly);
            priorityField.RegisterValueChangedCallback(evt =>
            {
                route.priority = evt.newValue;
                OnDataModified?.Invoke();
            });
            basicSection.Add(priorityField);

            var flagsRow = new VisualElement();
            flagsRow.AddToClassList("mce-row-wrap");

            var onceOnlyToggle = new Toggle("1회성 대화 (onceOnly)") { value = route.onceOnly };
            onceOnlyToggle.style.marginRight = 14;
            onceOnlyToggle.SetEnabled(!isReadOnly);
            onceOnlyToggle.RegisterValueChangedCallback(evt =>
            {
                route.onceOnly = evt.newValue;
                OnDataModified?.Invoke();
            });
            flagsRow.Add(onceOnlyToggle);

            var markSeenToggle = new Toggle("시작 시 열람 기록 (markDialogueSeenOnStart)") { value = route.markDialogueSeenOnStart };
            markSeenToggle.SetEnabled(!isReadOnly);
            markSeenToggle.RegisterValueChangedCallback(evt =>
            {
                route.markDialogueSeenOnStart = evt.newValue;
                OnDataModified?.Invoke();
            });
            flagsRow.Add(markSeenToggle);
            basicSection.Add(flagsRow);

            var descField = new TextField("메모 (description)") { value = route.description ?? string.Empty };
            descField.SetEnabled(!isReadOnly);
            descField.RegisterValueChangedCallback(evt =>
            {
                route.description = evt.newValue ?? string.Empty;
                OnDataModified?.Invoke();
            });
            basicSection.Add(descField);

            _root.Add(basicSection);

            // 3. 선언형 조건 빌더 (AND 조합)
            BuildConditionsSection(route, isReadOnly, flagIds, dialogueIds, relicIds, cardIds, weaponClasses);

            // 4. 선택적 luaPredicate 탈출구
            BuildLuaPredicateSection(route, isReadOnly, modId);

            // 5. 대화 완료 시 저장형 플래그 변이 빌더
            BuildMutationsSection(route, isReadOnly, flagIds, dialogueIds);
        }

        private void BuildConditionsSection(
            DialogueRouteData route,
            bool isReadOnly,
            List<string> flagIds,
            List<string> dialogueIds,
            List<string> relicIds,
            List<string> cardIds,
            List<string> weaponClasses)
        {
            var section = new VisualElement();
            section.AddToClassList("mce-section");

            var headerRow = new VisualElement();
            headerRow.AddToClassList("mce-row");
            var header = new Label($"발동 조건 ({route.conditions.Count}건 — 모두 충족 시 통과)");
            header.AddToClassList("mce-section-header");
            header.style.flexGrow = 1;
            headerRow.Add(header);

            var addCondBtn = new Button(() =>
            {
                route.conditions.Add(new NarrativeConditionData
                {
                    source = NarrativeConditionSource.DynamicQuery,
                    key = NarrativeConditionRegistry.KeyIsUsed,
                    op = NarrativeComparisonOp.Equal,
                    boolValue = false
                });
                OnDataModified?.Invoke();
                Rebuild();
            }) { text = "+ 조건 추가" };
            addCondBtn.AddToClassList("mce-primary-btn");
            addCondBtn.SetEnabled(!isReadOnly);
            headerRow.Add(addCondBtn);
            section.Add(headerRow);

            IReadOnlyList<NarrativeConditionDefinition> dynamicDefs = NarrativeConditionRegistry.GetAllDefinitions();
            var dynamicKeys = dynamicDefs.Select(d => d.Key).ToList();

            if (route.conditions.Count == 0)
            {
                var noneLabel = new Label("조건 없음 (무조건 매칭 — 기본 폴백 라우트용)");
                noneLabel.AddToClassList("mce-muted");
                section.Add(noneLabel);
            }

            for (int i = 0; i < route.conditions.Count; i++)
            {
                int idx = i;
                NarrativeConditionData cond = route.conditions[idx];
                if (cond == null) continue;

                var card = new VisualElement();
                card.AddToClassList("mce-subcard");

                var topRow = new VisualElement();
                topRow.AddToClassList("mce-row");

                var sourceField = new EnumField($"조건 #{idx + 1}", cond.source);
                sourceField.style.flexGrow = 1;
                sourceField.SetEnabled(!isReadOnly);
                sourceField.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue is NarrativeConditionSource nextSrc)
                    {
                        cond.source = nextSrc;
                        if (nextSrc == NarrativeConditionSource.DynamicQuery && string.IsNullOrEmpty(cond.key) && dynamicKeys.Count > 0)
                        {
                            cond.key = dynamicKeys[0];
                        }
                        OnDataModified?.Invoke();
                        Rebuild();
                    }
                });
                topRow.Add(sourceField);

                var negateToggle = new Toggle("NOT") { value = cond.negate };
                negateToggle.style.marginLeft = 6;
                negateToggle.SetEnabled(!isReadOnly);
                negateToggle.RegisterValueChangedCallback(evt =>
                {
                    cond.negate = evt.newValue;
                    OnDataModified?.Invoke();
                });
                topRow.Add(negateToggle);

                var removeBtn = new Button(() =>
                {
                    route.conditions.RemoveAt(idx);
                    OnDataModified?.Invoke();
                    Rebuild();
                }) { text = "삭제" };
                removeBtn.AddToClassList("mce-danger-btn");
                removeBtn.style.marginLeft = 6;
                removeBtn.SetEnabled(!isReadOnly);
                topRow.Add(removeBtn);
                card.Add(topRow);

                // 소스별 상세 필드 렌더링
                switch (cond.source)
                {
                    case NarrativeConditionSource.DynamicQuery:
                        BuildDynamicQueryFields(card, cond, isReadOnly, dynamicDefs, relicIds, cardIds, weaponClasses);
                        break;

                    case NarrativeConditionSource.FlagBool:
                        BuildTextWithQuickDropdown(card, "플래그 ID", cond.key, flagIds, isReadOnly, v =>
                        {
                            cond.key = v;
                            OnDataModified?.Invoke();
                        });
                        BuildBoolValueFields(card, cond, isReadOnly);
                        break;

                    case NarrativeConditionSource.FlagInt:
                        BuildTextWithQuickDropdown(card, "카운터 플래그 ID", cond.key, flagIds, isReadOnly, v =>
                        {
                            cond.key = v;
                            OnDataModified?.Invoke();
                        });
                        BuildIntValueFields(card, cond, isReadOnly);
                        break;

                    case NarrativeConditionSource.SeenDialogue:
                        string curSeenTarget = !string.IsNullOrWhiteSpace(cond.targetId) ? cond.targetId : cond.key;
                        BuildTextWithQuickDropdown(card, "열람 대화 ID", curSeenTarget, dialogueIds, isReadOnly, v =>
                        {
                            cond.targetId = v;
                            cond.key = v;
                            OnDataModified?.Invoke();
                        });
                        BuildBoolValueFields(card, cond, isReadOnly);
                        break;
                }

                section.Add(card);
            }

            _root.Add(section);
        }

        private void BuildDynamicQueryFields(
            VisualElement card,
            NarrativeConditionData cond,
            bool isReadOnly,
            IReadOnlyList<NarrativeConditionDefinition> defs,
            List<string> relicIds,
            List<string> cardIds,
            List<string> weaponClasses)
        {
            var labels = defs.Select(d => $"{d.Key} — {d.DisplayName}").ToList();
            var keys = defs.Select(d => d.Key).ToList();

            int selectedIdx = keys.FindIndex(k => string.Equals(k, cond.key, StringComparison.OrdinalIgnoreCase));
            if (selectedIdx < 0 && keys.Count > 0)
            {
                selectedIdx = 0;
                cond.key = keys[0];
            }

            if (labels.Count > 0)
            {
                var queryDrop = new DropdownField("동적 조건 (Live Query)", labels, Math.Max(0, selectedIdx));
                queryDrop.SetEnabled(!isReadOnly);
                queryDrop.RegisterValueChangedCallback(_ =>
                {
                    if (queryDrop.index >= 0 && queryDrop.index < keys.Count)
                    {
                        cond.key = keys[queryDrop.index];
                        OnDataModified?.Invoke();
                        Rebuild();
                    }
                });
                card.Add(queryDrop);
            }

            if (!NarrativeConditionRegistry.TryGetDefinition(cond.key, out NarrativeConditionDefinition def))
            {
                return;
            }

            if (def.RequiresTargetId)
            {
                List<string> targetPool = def.TargetKind switch
                {
                    NarrativeConditionTargetKind.RelicId => relicIds,
                    NarrativeConditionTargetKind.CardId => cardIds,
                    NarrativeConditionTargetKind.WeaponClass => weaponClasses,
                    _ => new List<string>()
                };

                BuildTextWithQuickDropdown(card, $"대상 ID ({def.TargetKind})", cond.targetId, targetPool, isReadOnly, v =>
                {
                    cond.targetId = v;
                    OnDataModified?.Invoke();
                });
            }

            switch (def.ValueType)
            {
                case NarrativeConditionValueType.Bool:
                    BuildBoolValueFields(card, cond, isReadOnly);
                    break;
                case NarrativeConditionValueType.Int:
                    BuildIntValueFields(card, cond, isReadOnly);
                    break;
                case NarrativeConditionValueType.Float:
                    BuildFloatValueFields(card, cond, isReadOnly);
                    break;
                case NarrativeConditionValueType.String:
                    List<string> strPool = def.ValueSuggestionKind == NarrativeConditionTargetKind.WeaponClass
                        ? weaponClasses
                        : new List<string>();
                    BuildStringValueFields(card, cond, isReadOnly, strPool);
                    break;
            }
        }

        private void BuildBoolValueFields(VisualElement card, NarrativeConditionData cond, bool isReadOnly)
        {
            var row = new VisualElement();
            row.AddToClassList("mce-row");

            var opField = new EnumField("비교", cond.op == NarrativeComparisonOp.NotEqual ? NarrativeComparisonOp.NotEqual : NarrativeComparisonOp.Equal);
            opField.style.width = 180;
            opField.SetEnabled(!isReadOnly);
            opField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is NarrativeComparisonOp op)
                {
                    cond.op = op;
                    OnDataModified?.Invoke();
                }
            });
            row.Add(opField);

            var valToggle = new Toggle("기대값 (true/false)") { value = cond.boolValue };
            valToggle.style.marginLeft = 8;
            valToggle.SetEnabled(!isReadOnly);
            valToggle.RegisterValueChangedCallback(evt =>
            {
                cond.boolValue = evt.newValue;
                OnDataModified?.Invoke();
            });
            row.Add(valToggle);
            card.Add(row);
        }

        private void BuildIntValueFields(VisualElement card, NarrativeConditionData cond, bool isReadOnly)
        {
            var row = new VisualElement();
            row.AddToClassList("mce-row");

            var opField = new EnumField("비교", cond.op);
            opField.style.flexGrow = 1;
            opField.SetEnabled(!isReadOnly);
            opField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is NarrativeComparisonOp op)
                {
                    cond.op = op;
                    OnDataModified?.Invoke();
                }
            });
            row.Add(opField);

            var valField = new IntegerField("기준값") { value = cond.intValue };
            valField.style.width = 160;
            valField.style.marginLeft = 6;
            valField.SetEnabled(!isReadOnly);
            valField.RegisterValueChangedCallback(evt =>
            {
                cond.intValue = evt.newValue;
                OnDataModified?.Invoke();
            });
            row.Add(valField);
            card.Add(row);
        }

        private void BuildFloatValueFields(VisualElement card, NarrativeConditionData cond, bool isReadOnly)
        {
            var row = new VisualElement();
            row.AddToClassList("mce-row");

            var opField = new EnumField("비교", cond.op);
            opField.style.flexGrow = 1;
            opField.SetEnabled(!isReadOnly);
            opField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is NarrativeComparisonOp op)
                {
                    cond.op = op;
                    OnDataModified?.Invoke();
                }
            });
            row.Add(opField);

            var valField = new FloatField("기준값 (0.0~1.0)") { value = cond.floatValue };
            valField.style.width = 180;
            valField.style.marginLeft = 6;
            valField.SetEnabled(!isReadOnly);
            valField.RegisterValueChangedCallback(evt =>
            {
                cond.floatValue = evt.newValue;
                OnDataModified?.Invoke();
            });
            row.Add(valField);
            card.Add(row);
        }

        private void BuildStringValueFields(VisualElement card, NarrativeConditionData cond, bool isReadOnly, List<string> choices)
        {
            var opField = new EnumField("비교", cond.op == NarrativeComparisonOp.NotEqual ? NarrativeComparisonOp.NotEqual : NarrativeComparisonOp.Equal);
            opField.SetEnabled(!isReadOnly);
            opField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is NarrativeComparisonOp op)
                {
                    cond.op = op;
                    OnDataModified?.Invoke();
                }
            });
            card.Add(opField);

            BuildTextWithQuickDropdown(card, "기대 문자열", cond.stringValue, choices, isReadOnly, v =>
            {
                cond.stringValue = v;
                OnDataModified?.Invoke();
            });
        }

        private void BuildLuaPredicateSection(DialogueRouteData route, bool isReadOnly, string modId)
        {
            var section = new VisualElement();
            section.AddToClassList("mce-section");

            var header = new Label("특수 조건 탈출구 (luaPredicate — 선택 사항)");
            header.AddToClassList("mce-section-header");
            section.Add(header);

            var row = new VisualElement();
            row.AddToClassList("mce-row");

            var predField = new TextField("Predicate 스크립트") { value = route.luaPredicate ?? string.Empty };
            predField.style.flexGrow = 1;
            predField.SetEnabled(!isReadOnly);

            _inlineLuaFoldout = new Foldout
            {
                text = "Predicate Lua 빠른 편집 & 정적 린트",
                value = false
            };
            _inlineLuaFoldout.style.marginTop = 4;

            _inlineLuaEditor = new InlineLuaEditorElement(_repo, _luaLinter);
            _inlineLuaEditor.OnBufferChanged += () => OnLuaBufferChanged?.Invoke();
            _inlineLuaEditor.OnScriptSaved += _ => OnLuaBufferChanged?.Invoke();
            _inlineLuaEditor.OnStatusNotification += msg => OnStatusNotification?.Invoke(msg);
            _inlineLuaFoldout.Add(_inlineLuaEditor);

            void BindInlinePredicate()
            {
                string raw = (route.luaPredicate ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    _inlineLuaFoldout.style.display = DisplayStyle.None;
                    _inlineLuaEditor.Bind(string.Empty, false, isReadOnly, new LuaLintContext { Kind = ModLuaScriptKind.Predicate, ModId = modId }, null);
                    return;
                }

                _inlineLuaFoldout.style.display = DisplayStyle.Flex;
                string norm = ModContentValidator.NormalizeChoiceLuaScriptName(raw);
                string path = _repo.ResolvePredicateLuaPath(
                    modId,
                    norm,
                    out bool exists,
                    out bool isCaseMismatch,
                    out string actualBaseName,
                    out string resolvedModId);
                bool isFromLowerLayer = exists &&
                                        !string.IsNullOrEmpty(resolvedModId) &&
                                        !string.Equals(resolvedModId, modId, StringComparison.OrdinalIgnoreCase);
                bool effectiveReadOnly = isReadOnly || isFromLowerLayer;
                var lintCtx = new LuaLintContext
                {
                    Kind = ModLuaScriptKind.Predicate,
                    ModId = modId,
                    FieldKeyPrefix = "luaPredicate",
                    ExpectedBaseName = norm,
                    ActualDiskBaseName = actualBaseName,
                    IsCaseMismatch = isCaseMismatch
                };
                _inlineLuaEditor.Bind(path, exists, effectiveReadOnly, lintCtx, () => ModLuaScaffoldTemplates.BuildPredicateLuaTemplate(norm));
            }

            predField.RegisterValueChangedCallback(evt =>
            {
                route.luaPredicate = evt.newValue ?? string.Empty;
                BindInlinePredicate();
                OnDataModified?.Invoke();
            });
            row.Add(predField);

            var openOrCreateBtn = new Button(() =>
            {
                string norm = ModContentValidator.NormalizeChoiceLuaScriptName(route.luaPredicate);
                if (string.IsNullOrWhiteSpace(norm))
                {
                    norm = (route.routeId ?? "NewRoute") + "_Predicate";
                    route.luaPredicate = norm;
                    predField.SetValueWithoutNotify(norm);
                    OnDataModified?.Invoke();
                }

                string path = _repo.ResolvePredicateLuaPath(modId, norm, out bool exists);
                if (!exists && !string.IsNullOrEmpty(path))
                {
                    _repo.FileSystem.WriteAllText(path, ModLuaScaffoldTemplates.BuildPredicateLuaTemplate(norm));
                    _repo.RefreshLuaScriptIndices();
                    OnStatusNotification?.Invoke($"Predicate Lua 생성됨: {norm}.lua");
                }

                BindInlinePredicate();
                OnLuaBufferChanged?.Invoke();

                if (!string.IsNullOrEmpty(path) && _repo.FileSystem.FileExists(path))
                {
                    InternalEditorUtility.OpenFileAtLineExternal(path, 1);
                }
            }) { text = "Lua 외부 열기" };
            openOrCreateBtn.style.marginLeft = 4;
            openOrCreateBtn.SetEnabled(!isReadOnly);
            row.Add(openOrCreateBtn);
            section.Add(row);

            var hint = new Label("Scripts/Predicates/<이름>.lua의 Evaluate(ctx)를 호출합니다. 에디터 Preview에서는 가상 토글로 우회합니다.");
            hint.AddToClassList("mce-muted");
            section.Add(hint);

            section.Add(_inlineLuaFoldout);
            BindInlinePredicate();

            _root.Add(section);
        }

        private void BuildMutationsSection(DialogueRouteData route, bool isReadOnly, List<string> flagIds, List<string> dialogueIds)
        {
            var section = new VisualElement();
            section.AddToClassList("mce-section");

            var headerRow = new VisualElement();
            headerRow.AddToClassList("mce-row");
            var header = new Label($"대화 완료 시 자동 플래그 갱신 ({route.onCompleteSetFlags.Count}건)");
            header.AddToClassList("mce-section-header");
            header.style.flexGrow = 1;
            headerRow.Add(header);

            var addMutBtn = new Button(() =>
            {
                route.onCompleteSetFlags.Add(new NarrativeFlagMutationData
                {
                    flagId = flagIds.Count > 0 ? flagIds[0] : string.Empty,
                    operation = NarrativeFlagMutationOp.SetBool,
                    boolValue = true,
                    intValue = 1
                });
                OnDataModified?.Invoke();
                Rebuild();
            }) { text = "+ 갱신 추가" };
            addMutBtn.AddToClassList("mce-primary-btn");
            addMutBtn.SetEnabled(!isReadOnly);
            headerRow.Add(addMutBtn);
            section.Add(headerRow);

            for (int i = 0; i < route.onCompleteSetFlags.Count; i++)
            {
                int idx = i;
                NarrativeFlagMutationData mut = route.onCompleteSetFlags[idx];
                if (mut == null) continue;

                var card = new VisualElement();
                card.AddToClassList("mce-subcard");

                var topRow = new VisualElement();
                topRow.AddToClassList("mce-row");

                var opField = new EnumField($"연산 #{idx + 1}", mut.operation);
                opField.style.flexGrow = 1;
                opField.SetEnabled(!isReadOnly);
                opField.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue is NarrativeFlagMutationOp op)
                    {
                        mut.operation = op;
                        OnDataModified?.Invoke();
                        Rebuild();
                    }
                });
                topRow.Add(opField);

                var removeBtn = new Button(() =>
                {
                    route.onCompleteSetFlags.RemoveAt(idx);
                    OnDataModified?.Invoke();
                    Rebuild();
                }) { text = "삭제" };
                removeBtn.AddToClassList("mce-danger-btn");
                removeBtn.style.marginLeft = 6;
                removeBtn.SetEnabled(!isReadOnly);
                topRow.Add(removeBtn);
                card.Add(topRow);

                List<string> pool = mut.operation == NarrativeFlagMutationOp.MarkSeen ? dialogueIds : flagIds;
                string label = mut.operation == NarrativeFlagMutationOp.MarkSeen ? "열람 처리할 dialogueID" : "대상 플래그 ID";
                BuildTextWithQuickDropdown(card, label, mut.flagId, pool, isReadOnly, v =>
                {
                    mut.flagId = v;
                    OnDataModified?.Invoke();
                });

                if (mut.operation == NarrativeFlagMutationOp.SetBool)
                {
                    var boolToggle = new Toggle("설정값 (boolValue)") { value = mut.boolValue };
                    boolToggle.SetEnabled(!isReadOnly);
                    boolToggle.RegisterValueChangedCallback(evt =>
                    {
                        mut.boolValue = evt.newValue;
                        OnDataModified?.Invoke();
                    });
                    card.Add(boolToggle);
                }
                else if (mut.operation == NarrativeFlagMutationOp.SetInt || mut.operation == NarrativeFlagMutationOp.AddInt)
                {
                    string intLabel = mut.operation == NarrativeFlagMutationOp.AddInt ? "증감량 (delta)" : "설정값 (intValue)";
                    var intField = new IntegerField(intLabel) { value = mut.intValue };
                    intField.SetEnabled(!isReadOnly);
                    intField.RegisterValueChangedCallback(evt =>
                    {
                        mut.intValue = evt.newValue;
                        OnDataModified?.Invoke();
                    });
                    card.Add(intField);
                }

                section.Add(card);
            }

            _root.Add(section);
        }

        private static void BuildTextWithQuickDropdown(
            VisualElement parent,
            string label,
            string currentValue,
            List<string> choices,
            bool isReadOnly,
            Action<string> onChanged)
        {
            var row = new VisualElement();
            row.AddToClassList("mce-row");

            var textField = new TextField(label) { value = currentValue ?? string.Empty };
            textField.style.flexGrow = 1;
            textField.SetEnabled(!isReadOnly);
            textField.RegisterValueChangedCallback(evt => onChanged?.Invoke(evt.newValue ?? string.Empty));
            row.Add(textField);

            if (choices != null && choices.Count > 0)
            {
                var items = new List<string> { "(목록 선택)" };
                items.AddRange(choices);
                var drop = new DropdownField(items, 0);
                drop.style.width = 140;
                drop.style.marginLeft = 4;
                drop.SetEnabled(!isReadOnly);
                drop.RegisterValueChangedCallback(evt =>
                {
                    if (drop.index > 0)
                    {
                        string picked = evt.newValue ?? string.Empty;
                        textField.SetValueWithoutNotify(picked);
                        drop.SetValueWithoutNotify(items[0]);
                        onChanged?.Invoke(picked);
                    }
                });
                row.Add(drop);
            }

            parent.Add(row);
        }

        private static string GetSourceBadgeClass(ModOverrideState state)
        {
            switch (state)
            {
                case ModOverrideState.Override: return "mce-badge-override";
                case ModOverrideState.ModOnly: return "mce-badge-modonly";
                case ModOverrideState.Shadowed: return "mce-badge-shadowed";
                default: return "mce-badge-core";
            }
        }
    }
}
