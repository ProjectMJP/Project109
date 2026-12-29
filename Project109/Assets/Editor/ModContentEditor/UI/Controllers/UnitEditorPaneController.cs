using System;
using System.Collections.Generic;
using System.Linq;
using Project109.ModContentEditor.Core.Preview;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.UI.Controls;
using UnityEditor;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// 유닛(NPCUnitData) 편집 폼 컨트롤러입니다.
    /// Addressables "Model" 프리팹 계약 검증, 스탯 하한 안내, AI Lua 사용 카드/전투 참조 바로가기를 포함합니다.
    /// </summary>
    public sealed class UnitEditorPaneController
    {
        private const string PaneUxmlPath = "Assets/Editor/ModContentEditor/UI/Assets/UnitEditorPane.uxml";

        private static readonly string[] MonsterTypeChoices = { "Normal", "Elite", "Boss", "Minion" };
        private static readonly string[] PresetUnitTags = { "Large" };

        private readonly VisualElement _root;
        private readonly ModWorkspaceRepository _repo;
        private readonly IPrefabAddressValidator _prefabValidator;
        private readonly ModLuaStaticLinter _luaLinter;

        private ModRecord<NPCUnitData> _record;
        private bool _isReadOnly;
        private InlineLuaEditorElement _inlineLuaEditor;
        private VisualElement _inlineLuaHost;
        private Button _inlineLuaToggleBtn;
        private Label _luaStatusBadge;
        private Button _luaExternalBtn;
        private bool _isInlineLuaExpanded;

        public event Action OnDataModified;
        public event Action OnLuaBufferChanged;
        public event Action<string> OnStatusNotification;
        public event Action OnRequestRename;
        public event Action OnRequestCreateOverride;
        public event Action OnRequestRevertOverride;
        public event Action OnRequestCreateOrOpenLua;
        public event Action<string> OnJumpToCardRequested;

        public UnitEditorPaneController(ModWorkspaceRepository repo, IPrefabAddressValidator prefabValidator, ModLuaStaticLinter luaLinter = null)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _prefabValidator = prefabValidator;
            _luaLinter = luaLinter ?? new ModLuaStaticLinter(_repo);

            VisualTreeAsset uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(PaneUxmlPath);
            if (uxml != null)
            {
                _root = uxml.CloneTree();
            }
            else
            {
                _root = new VisualElement();
            }
        }

        public VisualElement Root => _root;

        public void Bind(ModRecord<NPCUnitData> record)
        {
            bool changedRecord = !ReferenceEquals(_record, record);
            _record = record;
            _isReadOnly = record == null || record.IsReadOnlyFromLowerLayer;
            if (changedRecord)
            {
                _isInlineLuaExpanded = false;
            }

            if (record == null || record.Data == null)
            {
                _root.Clear();
                _root.Add(new Label("편집할 유닛을 선택하세요."));
                return;
            }

            BuildHeader();
            BuildBasicSection();
            BuildStatsSection();
            BuildFlagsSection();
            BuildGoldSection();
            BuildReferencesSection();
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

        public void FocusField(string fieldKey)
        {
            if (string.IsNullOrEmpty(fieldKey)) return;

            int? targetLine = InlineLuaEditorElement.TryExtractLineNumber(fieldKey);
            string baseKey = InlineLuaEditorElement.StripLineSuffix(fieldKey);

            if (baseKey.StartsWith("luaScript", StringComparison.OrdinalIgnoreCase))
            {
                SetInlineLuaExpanded(true);
                _inlineLuaEditor?.FocusLine(targetLine ?? 1);
                return;
            }

            string foldName = "fold-unit-basic";
            if (baseKey.StartsWith("characterStat", StringComparison.OrdinalIgnoreCase)) foldName = "fold-unit-stats";
            else if (baseKey.StartsWith("minDropGold", StringComparison.OrdinalIgnoreCase) || baseKey.StartsWith("maxDropGold", StringComparison.OrdinalIgnoreCase)) foldName = "fold-unit-gold";

            Foldout fold = _root.Q<Foldout>(foldName);
            if (fold != null) fold.value = true;
        }

        private void SetInlineLuaExpanded(bool expanded)
        {
            _isInlineLuaExpanded = expanded;
            if (_inlineLuaHost != null)
            {
                _inlineLuaHost.style.display = _isInlineLuaExpanded ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_inlineLuaToggleBtn != null)
            {
                _inlineLuaToggleBtn.text = _isInlineLuaExpanded ? "인라인 빠른 편집 ▲" : "인라인 빠른 편집 ▼";
            }
        }

        private void NotifyModified()
        {
            OnDataModified?.Invoke();
        }

        private void BuildHeader()
        {
            VisualElement host = _root.Q("unit-header-section");
            if (host == null) return;
            host.Clear();

            NPCUnitData unit = _record.Data;
            var idRow = new VisualElement();
            idRow.AddToClassList("mce-row");

            var idField = new TextField("unitId") { value = unit.unitId ?? string.Empty, isReadOnly = true };
            idField.AddToClassList("mce-readonly-id");
            idField.style.flexGrow = 1;
            idRow.Add(idField);

            var renameBtn = new Button(() => OnRequestRename?.Invoke()) { text = "Rename ID" };
            renameBtn.SetEnabled(!_isReadOnly);
            renameBtn.style.marginLeft = 6;
            idRow.Add(renameBtn);
            host.Add(idRow);

            var badgeRow = new VisualElement();
            badgeRow.AddToClassList("mce-row-wrap");

            var sourceBadge = new Label(_record.OverrideMetadata.GetBadgeText());
            sourceBadge.AddToClassList("mce-badge");
            sourceBadge.AddToClassList(GetSourceBadgeClass(_record.OverrideMetadata.State));
            badgeRow.Add(sourceBadge);

            if (_record.IsReadOnlyFromLowerLayer)
            {
                var roBadge = new Label("읽기 전용 (하위 레이어)");
                roBadge.AddToClassList("mce-badge");
                roBadge.AddToClassList("mce-badge-info");
                badgeRow.Add(roBadge);

                var overrideBtn = new Button(() => OnRequestCreateOverride?.Invoke()) { text = "이 모드에서 오버라이드 생성" };
                overrideBtn.AddToClassList("mce-primary-btn");
                overrideBtn.style.marginLeft = 6;
                badgeRow.Add(overrideBtn);
            }
            else if (_record.OverrideMetadata.State == ModOverrideState.Override)
            {
                var revertBtn = new Button(() => OnRequestRevertOverride?.Invoke()) { text = "오버라이드 삭제(원복)" };
                revertBtn.AddToClassList("mce-danger-btn");
                revertBtn.style.marginLeft = 6;
                badgeRow.Add(revertBtn);
            }

            string luaPath = _repo.ResolveUnitLuaPath(_record.ModId, unit.unitId, out bool luaExists, out bool isCaseMismatch, out string actualBaseName);
            _luaStatusBadge = new Label(luaExists ? "AI Lua 존재" : "AI Lua 없음");
            _luaStatusBadge.AddToClassList("mce-badge");
            _luaStatusBadge.AddToClassList(luaExists ? "mce-badge-modonly" : "mce-badge-warn");
            badgeRow.Add(_luaStatusBadge);

            _luaExternalBtn = new Button(() => OnRequestCreateOrOpenLua?.Invoke())
            {
                text = luaExists ? "AI Lua 외부 열기" : "최소 AI Lua 템플릿 생성"
            };
            _luaExternalBtn.style.marginLeft = 6;
            badgeRow.Add(_luaExternalBtn);

            _inlineLuaToggleBtn = new Button(() =>
            {
                SetInlineLuaExpanded(!_isInlineLuaExpanded);
                if (_isInlineLuaExpanded)
                {
                    _inlineLuaEditor?.FocusLine(1);
                }
            })
            {
                text = _isInlineLuaExpanded ? "인라인 빠른 편집 ▲" : "인라인 빠른 편집 ▼"
            };
            _inlineLuaToggleBtn.style.marginLeft = 4;
            badgeRow.Add(_inlineLuaToggleBtn);

            host.Add(badgeRow);

            // 헤더 하단 접이식 인라인 AI Lua 편집 패널
            _inlineLuaHost = new VisualElement { name = "unit-inline-lua-host" };
            _inlineLuaHost.style.display = _isInlineLuaExpanded ? DisplayStyle.Flex : DisplayStyle.None;

            _inlineLuaEditor = new InlineLuaEditorElement(_repo, _luaLinter);
            _inlineLuaEditor.OnBufferChanged += () => OnLuaBufferChanged?.Invoke();
            _inlineLuaEditor.OnScriptSaved += _ =>
            {
                RefreshLuaHeaderBadges();
                BuildReferencesSection();
                OnLuaBufferChanged?.Invoke();
            };
            _inlineLuaEditor.OnStatusNotification += msg => OnStatusNotification?.Invoke(msg);

            var lintCtx = new LuaLintContext
            {
                Kind = ModLuaScriptKind.Unit,
                ModId = _record.ModId,
                FieldKeyPrefix = "luaScript",
                ExpectedBaseName = unit.unitId ?? string.Empty,
                ActualDiskBaseName = actualBaseName,
                IsCaseMismatch = isCaseMismatch
            };

            _inlineLuaEditor.Bind(
                luaPath,
                luaExists,
                _isReadOnly,
                lintCtx,
                () => ModLuaScaffoldTemplates.BuildUnitLuaTemplate(unit));

            _inlineLuaHost.Add(_inlineLuaEditor);
            host.Add(_inlineLuaHost);
        }

        private void RefreshLuaHeaderBadges()
        {
            if (_record == null || _record.Data == null) return;
            _repo.ResolveUnitLuaPath(_record.ModId, _record.Data.unitId, out bool luaExists);
            if (_luaStatusBadge != null)
            {
                _luaStatusBadge.text = luaExists ? "AI Lua 존재" : "AI Lua 없음";
                _luaStatusBadge.RemoveFromClassList("mce-badge-modonly");
                _luaStatusBadge.RemoveFromClassList("mce-badge-warn");
                _luaStatusBadge.AddToClassList(luaExists ? "mce-badge-modonly" : "mce-badge-warn");
            }
            if (_luaExternalBtn != null)
            {
                _luaExternalBtn.text = luaExists ? "AI Lua 외부 열기" : "최소 AI Lua 템플릿 생성";
            }
        }

        private void BuildBasicSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-unit-basic");
            if (fold == null) return;
            fold.Clear();

            NPCUnitData unit = _record.Data;

            if (_record.OverrideMetadata.HasLocalizedNameKey)
            {
                var notice = new Label($"다국어 파일({_record.OverrideMetadata.LocalizedNameSource})에 '{unit.unitId}.name' 키가 존재하여 인게임 표시 시 우선 적용됩니다.");
                notice.AddToClassList("mce-notice-box");
                fold.Add(notice);
            }

            var nameField = new TextField("displayName") { value = unit.displayName ?? string.Empty };
            nameField.SetEnabled(!_isReadOnly);
            nameField.RegisterValueChangedCallback(evt => { unit.displayName = string.IsNullOrEmpty(evt.newValue) ? null : evt.newValue; NotifyModified(); });
            fold.Add(nameField);

            // prefabAddress + 유효 "Model" 프리팹 드롭다운 + 실시간 검증 배지
            var prefabStatusLabel = new Label();
            prefabStatusLabel.AddToClassList("mce-muted");
            prefabStatusLabel.style.whiteSpace = WhiteSpace.Normal;

            void UpdatePrefabValidation()
            {
                if (_prefabValidator == null)
                {
                    prefabStatusLabel.text = "프리팹 검증기 미연결";
                    return;
                }

                string effectiveAddr = !string.IsNullOrWhiteSpace(unit.prefabAddress) ? unit.prefabAddress.Trim() : unit.unitId;
                PrefabValidationResult res = _prefabValidator.ValidateUnitPrefab(effectiveAddr);
                prefabStatusLabel.text = string.IsNullOrWhiteSpace(unit.prefabAddress)
                    ? $"(미지정 → unitId '{unit.unitId}' 폴백) {(res.IsValid ? "✓ " : "⚠ ")}{res.Message}"
                    : $"{(res.IsValid ? "✓ " : "⚠ ")}{res.Message}";
            }

            var prefabField = new TextField("prefabAddress") { value = unit.prefabAddress ?? string.Empty };
            prefabField.SetEnabled(!_isReadOnly);
            prefabField.RegisterValueChangedCallback(evt =>
            {
                unit.prefabAddress = string.IsNullOrWhiteSpace(evt.newValue) ? null : evt.newValue.Trim();
                UpdatePrefabValidation();
                NotifyModified();
            });
            fold.Add(prefabField);

            if (_prefabValidator != null)
            {
                IReadOnlyList<string> validModels = _prefabValidator.GetValidModelPrefabAddresses();
                if (validModels != null && validModels.Count > 0)
                {
                    var choices = new List<string> { "(선택하여 적용)" };
                    choices.AddRange(validModels);
                    var modelDrop = new DropdownField("유효 Model 프리팹 목록", choices, 0);
                    modelDrop.SetEnabled(!_isReadOnly);
                    modelDrop.RegisterValueChangedCallback(evt =>
                    {
                        if (evt.newValue == choices[0]) return;
                        unit.prefabAddress = evt.newValue;
                        prefabField.SetValueWithoutNotify(evt.newValue);
                        UpdatePrefabValidation();
                        NotifyModified();
                    });
                    fold.Add(modelDrop);
                }
            }
            fold.Add(prefabStatusLabel);
            UpdatePrefabValidation();

            // className (자동완성 칩 + 자유 입력)
            var classField = new TextField("className") { value = unit.className ?? string.Empty };
            classField.SetEnabled(!_isReadOnly);
            classField.RegisterValueChangedCallback(evt => { unit.className = string.IsNullOrWhiteSpace(evt.newValue) ? null : evt.newValue.Trim(); NotifyModified(); });
            fold.Add(classField);

            List<string> knownClasses = _repo.CollectKnownUnitClassNames();
            if (knownClasses.Count > 0)
            {
                var classChips = new VisualElement();
                classChips.AddToClassList("mce-row-wrap");
                classChips.Add(new Label("기존 값: ") { style = { marginRight = 4 } });
                for (int i = 0; i < knownClasses.Count; i++)
                {
                    string cls = knownClasses[i];
                    var chip = new Button(() =>
                    {
                        if (_isReadOnly) return;
                        unit.className = cls;
                        classField.SetValueWithoutNotify(cls);
                        NotifyModified();
                    })
                    { text = cls };
                    chip.AddToClassList("mce-chip");
                    chip.SetEnabled(!_isReadOnly);
                    classChips.Add(chip);
                }
                fold.Add(classChips);
            }

            string curMonsterType = MonsterTypeChoices.Contains(unit.monsterType) ? unit.monsterType : MonsterTypeChoices[0];
            var typeDrop = new DropdownField("monsterType", MonsterTypeChoices.ToList(), curMonsterType);
            typeDrop.SetEnabled(!_isReadOnly);
            typeDrop.RegisterValueChangedCallback(evt => { unit.monsterType = evt.newValue; NotifyModified(); });
            fold.Add(typeDrop);

            var levelField = new IntegerField("appearLevel") { value = unit.appearLevel };
            levelField.SetEnabled(!_isReadOnly);
            levelField.RegisterValueChangedCallback(evt => { unit.appearLevel = evt.newValue; NotifyModified(); });
            fold.Add(levelField);

            var threatField = new IntegerField("threatCost") { value = unit.threatCost };
            threatField.SetEnabled(!_isReadOnly);
            threatField.RegisterValueChangedCallback(evt => { unit.threatCost = evt.newValue; NotifyModified(); });
            fold.Add(threatField);
        }

        private void BuildStatsSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-unit-stats");
            if (fold == null) return;
            fold.Clear();

            NPCUnitData unit = _record.Data;
            if (unit.characterStat == null) unit.characterStat = new CharacterStat();

            var hpField = new FloatField("maxHealth") { value = unit.characterStat.maxHealth };
            hpField.SetEnabled(!_isReadOnly);
            hpField.RegisterValueChangedCallback(evt => { unit.characterStat.maxHealth = evt.newValue; NotifyModified(); });
            fold.Add(hpField);

            var stamField = new FloatField("maxStamina (런타임 하한 4)") { value = unit.characterStat.maxStamina };
            stamField.SetEnabled(!_isReadOnly);
            stamField.RegisterValueChangedCallback(evt => { unit.characterStat.maxStamina = evt.newValue; NotifyModified(); });
            fold.Add(stamField);

            var regenField = new FloatField("staminaRegenPerSecond (런타임 하한 0.5)") { value = unit.characterStat.staminaRegenPerSecond };
            regenField.SetEnabled(!_isReadOnly);
            regenField.RegisterValueChangedCallback(evt => { unit.characterStat.staminaRegenPerSecond = evt.newValue; NotifyModified(); });
            fold.Add(regenField);

            var moveField = new IntegerField("moveStaminaCost (런타임 하한 1)") { value = unit.characterStat.moveStaminaCost };
            moveField.SetEnabled(!_isReadOnly);
            moveField.RegisterValueChangedCallback(evt => { unit.characterStat.moveStaminaCost = Math.Max(CharacterStat.MinMoveStaminaCost, evt.newValue); NotifyModified(); });
            fold.Add(moveField);
        }

        private void BuildFlagsSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-unit-flags");
            if (fold == null) return;
            fold.Clear();

            NPCUnitData unit = _record.Data;
            if (unit.unitTags == null) unit.unitTags = new List<string>();

            var atbToggle = new Toggle("hasATBTurn") { value = unit.hasATBTurn };
            atbToggle.SetEnabled(!_isReadOnly);
            atbToggle.RegisterValueChangedCallback(evt => { unit.hasATBTurn = evt.newValue; NotifyModified(); });
            fold.Add(atbToggle);

            var tauntToggle = new Toggle("isTaunt") { value = unit.isTaunt };
            tauntToggle.SetEnabled(!_isReadOnly);
            tauntToggle.RegisterValueChangedCallback(evt => { unit.isTaunt = evt.newValue; NotifyModified(); });
            fold.Add(tauntToggle);

            var tagLabel = new Label("unitTags");
            tagLabel.AddToClassList("mce-muted");
            fold.Add(tagLabel);

            var tagRow = new VisualElement();
            tagRow.AddToClassList("mce-row-wrap");
            var allTags = new HashSet<string>(PresetUnitTags, StringComparer.OrdinalIgnoreCase);
            foreach (string t in unit.unitTags)
            {
                if (!string.IsNullOrEmpty(t)) allTags.Add(t);
            }

            void RebuildChips()
            {
                tagRow.Clear();
                foreach (string tag in allTags)
                {
                    bool active = unit.unitTags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
                    var chip = new Button { text = tag };
                    chip.AddToClassList("mce-chip");
                    if (active) chip.AddToClassList("mce-chip--selected");
                    chip.SetEnabled(!_isReadOnly);
                    chip.clicked += () =>
                    {
                        if (_isReadOnly) return;
                        int idx = unit.unitTags.FindIndex(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0) unit.unitTags.RemoveAt(idx);
                        else unit.unitTags.Add(tag);
                        RebuildChips();
                        NotifyModified();
                    };
                    tagRow.Add(chip);
                }
            }
            RebuildChips();
            fold.Add(tagRow);

            var customTagRow = new VisualElement();
            customTagRow.AddToClassList("mce-row");
            var customTagField = new TextField("커스텀 태그") { style = { flexGrow = 1 } };
            customTagField.SetEnabled(!_isReadOnly);
            var addTagBtn = new Button(() =>
            {
                if (_isReadOnly) return;
                string tag = (customTagField.value ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(tag)) return;
                if (!unit.unitTags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
                {
                    unit.unitTags.Add(tag);
                }
                allTags.Add(tag);
                customTagField.value = string.Empty;
                RebuildChips();
                NotifyModified();
            })
            { text = "추가" };
            addTagBtn.SetEnabled(!_isReadOnly);
            customTagRow.Add(customTagField);
            customTagRow.Add(addTagBtn);
            fold.Add(customTagRow);

            var bossToggle = new Toggle("isBoss") { value = unit.isBoss };
            bossToggle.SetEnabled(!_isReadOnly);
            bossToggle.RegisterValueChangedCallback(evt => { unit.isBoss = evt.newValue; NotifyModified(); });
            fold.Add(bossToggle);

            var phaseRow = new VisualElement();
            phaseRow.AddToClassList("mce-row");
            var phaseSlider = new Slider("phase2HealthRatioThreshold", 0f, 1f) { value = unit.phase2HealthRatioThreshold };
            phaseSlider.style.flexGrow = 1;
            phaseSlider.SetEnabled(!_isReadOnly);
            var phaseVal = new Label($"{unit.phase2HealthRatioThreshold:0.00}") { style = { width = 44, marginLeft = 6 } };
            phaseSlider.RegisterValueChangedCallback(evt =>
            {
                unit.phase2HealthRatioThreshold = evt.newValue;
                phaseVal.text = $"{evt.newValue:0.00}";
                NotifyModified();
            });
            phaseRow.Add(phaseSlider);
            phaseRow.Add(phaseVal);
            fold.Add(phaseRow);
        }

        private void BuildGoldSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-unit-gold");
            if (fold == null) return;
            fold.Clear();

            NPCUnitData unit = _record.Data;

            var minField = new IntegerField("minDropGoldAmount") { value = unit.minDropGoldAmount };
            minField.SetEnabled(!_isReadOnly);
            minField.RegisterValueChangedCallback(evt => { unit.minDropGoldAmount = evt.newValue; NotifyModified(); });
            fold.Add(minField);

            var maxField = new IntegerField("maxDropGoldAmount") { value = unit.maxDropGoldAmount };
            maxField.SetEnabled(!_isReadOnly);
            maxField.RegisterValueChangedCallback(evt => { unit.maxDropGoldAmount = evt.newValue; NotifyModified(); });
            fold.Add(maxField);
        }

        private void BuildReferencesSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-unit-refs");
            if (fold == null) return;
            fold.Clear();

            NPCUnitData unit = _record.Data;
            var scanner = new ModReferenceScanner(_repo);

            // 1. AI Lua 사용 카드 바로가기
            var cardHeader = new Label("AI Lua에서 참조하는 카드:");
            cardHeader.AddToClassList("mce-section-header");
            fold.Add(cardHeader);

            var knownCardIds = new HashSet<string>(_repo.GetCardsForActiveMod(includeInheritedLowerLayers: true).Select(r => r.Id), StringComparer.Ordinal);
            List<string> usedCards = scanner.ExtractCardIdsFromUnitLua(_record.ModId, unit.unitId, knownCardIds);
            if (usedCards.Count == 0)
            {
                var empty = new Label("(탐지된 카드 참조 없음)");
                empty.AddToClassList("mce-muted");
                fold.Add(empty);
            }
            else
            {
                var cardRow = new VisualElement();
                cardRow.AddToClassList("mce-row-wrap");
                for (int i = 0; i < usedCards.Count; i++)
                {
                    string cardId = usedCards[i];
                    var jumpBtn = new Button(() => OnJumpToCardRequested?.Invoke(cardId)) { text = cardId };
                    jumpBtn.AddToClassList("mce-chip");
                    cardRow.Add(jumpBtn);
                }
                fold.Add(cardRow);
            }

            // 2. Battles 참조 목록
            var battleHeader = new Label("이 유닛이 포함된 Battles YAML:");
            battleHeader.AddToClassList("mce-section-header");
            battleHeader.style.marginTop = 8;
            fold.Add(battleHeader);

            List<BattleUnitReference> battles = scanner.FindBattlesReferencingUnit(unit.unitId);
            if (battles.Count == 0)
            {
                var empty = new Label("(참조하는 Battle YAML 없음)");
                empty.AddToClassList("mce-muted");
                fold.Add(empty);
            }
            else
            {
                for (int i = 0; i < battles.Count; i++)
                {
                    BattleUnitReference b = battles[i];
                    var tags = new List<string>();
                    if (b.InMonsterNames) tags.Add("monsterNames");
                    if (b.InRequiredMonsters) tags.Add("requiredMonsters");
                    var lbl = new Label($"• [{b.ModId}] {b.BattleId}  ({string.Join(", ", tags)})");
                    lbl.AddToClassList("mce-muted");
                    fold.Add(lbl);
                }
            }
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
