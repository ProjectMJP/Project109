using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardTypes;
using GameItem.Types;
using Project109.ModContentEditor.Core.Preview;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.UI.Controls;
using Project109.ModContentEditor.Unity;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// 플레이어/적 카드 공용 편집 폼 컨트롤러입니다.
    /// </summary>
    public sealed class CardEditorPaneController
    {
        private const string PaneUxmlPath = "Assets/Editor/ModContentEditor/UI/Assets/CardEditorPane.uxml";
        private const string AutoVfxChoice = "(자동 추론 - 미지정)";

        private static readonly string[] CardTypeChoices = CardListFilter.CardTypeChoices;
        private static readonly string[] IntentTypeChoices = { "(자동)", "Attack", "Defend", "Buff", "Debuff", "Special" };
        private static readonly string[] AreaTypeChoices = { "Single", "HexFill", "HexRing", "HexCone", "DirectionalLine", "HexCross", "HexTri", "Pattern", "WholeMap" };
        private static readonly string[] CommonStatPresets =
        {
            "damage", "shield", "bleed", "vulnerable", "weak", "slow", "shatter", "burn",
            "thorns", "frenzy", "vigor", "strength", "fortress", "heal", "knockback", "duration", "hits"
        };

        private readonly VisualElement _root;
        private readonly ModWorkspaceRepository _repo;
        private readonly EditorIconPreviewLoader _iconLoader;

        private ModRecord<CardData> _record;
        private CardEditorTabKind _tabKind = CardEditorTabKind.PlayerCard;
        private bool _isReadOnly;

        private Label _rangeSummaryHeader;
        private Label _rangeSummaryBody;
        private Image _headerIconImage;
        private Label _headerIconStatusLabel;
        private Button _clearIconBtn;
        private CardPreviewElement _cardPreview;
        private HexAoEPreviewElement _hexPreview;
        private SpecialUpgradesSectionController _specialUpgradesCtrl;
        private UpgradeMatchPreviewController _upgradePreviewCtrl;
        private VisualElement _areaListContainer;
        private readonly ModLuaStaticLinter _luaLinter;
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

        public CardEditorPaneController(ModWorkspaceRepository repo, EditorIconPreviewLoader iconLoader, ModLuaStaticLinter luaLinter = null)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _iconLoader = iconLoader;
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

        public static bool ShouldShowPlayerOnlyFields(CardEditorTabKind tabKind)
        {
            return tabKind == CardEditorTabKind.PlayerCard;
        }

        public void Bind(ModRecord<CardData> record, CardEditorTabKind tabKind)
        {
            bool changedRecord = !ReferenceEquals(_record, record);
            _record = record;
            _tabKind = tabKind;
            _isReadOnly = record == null || record.IsReadOnlyFromLowerLayer;
            if (changedRecord)
            {
                _isInlineLuaExpanded = false;
            }

            if (record == null || record.Data == null)
            {
                _root.Clear();
                _root.Add(new Label("편집할 카드를 선택하세요."));
                return;
            }

            BuildHeader();
            BuildBasicSection();
            BuildValuesAndTagsSection();
            BuildTargetingSection();
            BuildAoESection();
            BuildSpecialUpgradesSection();
            BuildUpgradePreviewSection();
            BuildVfxSection();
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

        public void RefreshDerivedPreviews()
        {
            UpdateIconVisuals();
            UpdateCardPreview();
            UpdateRangeSummary();
            _hexPreview?.RefreshPreview();
            _upgradePreviewCtrl?.Refresh();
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

            string foldName = null;
            if (baseKey.StartsWith("vfx", StringComparison.OrdinalIgnoreCase)) foldName = "fold-vfx";
            else if (baseKey.StartsWith("target", StringComparison.OrdinalIgnoreCase)) foldName = "fold-targeting";
            else if (baseKey.StartsWith("defaultTags", StringComparison.OrdinalIgnoreCase) || baseKey.StartsWith("baseValues", StringComparison.OrdinalIgnoreCase)) foldName = "fold-values-tags";
            else if (baseKey.StartsWith("additionalEffectArea", StringComparison.OrdinalIgnoreCase)) foldName = "fold-aoe";
            else if (baseKey.StartsWith("specialUpgrades", StringComparison.OrdinalIgnoreCase)) foldName = "fold-special-upgrades";
            else foldName = "fold-basic";

            Foldout fold = _root.Q<Foldout>(foldName);
            if (fold != null)
            {
                fold.value = true;
            }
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
            UpdateCardPreview();
            UpdateRangeSummary();
            _hexPreview?.RefreshPreview();
            _upgradePreviewCtrl?.Refresh();
            OnDataModified?.Invoke();
        }

        private void BuildHeader()
        {
            VisualElement host = _root.Q("card-header-section");
            if (host == null) return;
            host.Clear();

            CardData card = _record.Data;
            var row = new VisualElement();
            row.AddToClassList("mce-row");

            // 아이콘 드래그&드롭 존 + 썸네일 미리보기
            var dropZone = new VisualElement { name = "icon-dropzone" };
            dropZone.AddToClassList("mce-icon-dropzone");
            if (_isReadOnly) dropZone.AddToClassList("mce-icon-dropzone--disabled");

            _headerIconImage = new Image { name = "header-icon-image" };
            _headerIconImage.scaleMode = ScaleMode.ScaleToFit;
            _headerIconImage.AddToClassList("mce-icon-dropzone-img");
            dropZone.Add(_headerIconImage);

            var dropHint = new Label(_isReadOnly ? "읽기 전용" : "이미지 드롭") { name = "header-icon-drop-hint" };
            dropHint.AddToClassList("mce-icon-dropzone-hint");
            dropZone.Add(dropHint);

            RegisterIconDropHandlers(dropZone);
            row.Add(dropZone);

            // ID & 메타 정보
            var metaCol = new VisualElement { style = { flexGrow = 1 } };
            var idRow = new VisualElement();
            idRow.AddToClassList("mce-row");

            var idField = new TextField("cardName") { value = card.cardName ?? string.Empty, isReadOnly = true };
            idField.AddToClassList("mce-readonly-id");
            idField.style.flexGrow = 1;
            idRow.Add(idField);

            var renameBtn = new Button(() => OnRequestRename?.Invoke()) { text = "Rename ID" };
            renameBtn.SetEnabled(!_isReadOnly);
            renameBtn.style.marginLeft = 6;
            idRow.Add(renameBtn);
            metaCol.Add(idRow);

            // 아이콘 선택/해제 컨트롤 + 규약 경로 표시
            var iconRow = new VisualElement();
            iconRow.AddToClassList("mce-icon-controls-row");

            var pickIconBtn = new Button(HandlePickIconClicked) { name = "btn-pick-icon", text = "아이콘 선택..." };
            pickIconBtn.SetEnabled(!_isReadOnly && CanEditCurrentCardIcon());
            iconRow.Add(pickIconBtn);

            _clearIconBtn = new Button(HandleClearIconClicked) { name = "btn-clear-icon", text = "아이콘 해제" };
            _clearIconBtn.AddToClassList("mce-danger-btn");
            _clearIconBtn.style.marginLeft = 4;
            iconRow.Add(_clearIconBtn);

            _headerIconStatusLabel = new Label { name = "label-icon-path-status" };
            _headerIconStatusLabel.AddToClassList("mce-muted");
            _headerIconStatusLabel.style.marginLeft = 8;
            iconRow.Add(_headerIconStatusLabel);
            metaCol.Add(iconRow);

            var badgeRow = new VisualElement();
            badgeRow.AddToClassList("mce-row-wrap");
            badgeRow.style.marginTop = 4;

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

            // 짝 Lua 상태 배지 및 열기/생성/인라인 빠른 편집
            string luaPath = _repo.ResolveCardLuaPath(_record.ModId, card.cardName, out bool luaExists, out bool isCaseMismatch, out string actualBaseName);
            _luaStatusBadge = new Label(luaExists ? "Lua 존재" : "Lua 없음");
            _luaStatusBadge.AddToClassList("mce-badge");
            _luaStatusBadge.AddToClassList(luaExists ? "mce-badge-modonly" : "mce-badge-warn");
            badgeRow.Add(_luaStatusBadge);

            _luaExternalBtn = new Button(() => OnRequestCreateOrOpenLua?.Invoke())
            {
                text = luaExists ? "Lua 외부 열기" : "최소 템플릿 Lua 생성"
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

            metaCol.Add(badgeRow);
            row.Add(metaCol);
            host.Add(row);

            // 헤더 하단 접이식 인라인 Lua 편집 패널
            _inlineLuaHost = new VisualElement { name = "card-inline-lua-host" };
            _inlineLuaHost.style.display = _isInlineLuaExpanded ? DisplayStyle.Flex : DisplayStyle.None;

            _inlineLuaEditor = new InlineLuaEditorElement(_repo, _luaLinter);
            _inlineLuaEditor.OnBufferChanged += () => OnLuaBufferChanged?.Invoke();
            _inlineLuaEditor.OnScriptSaved += _ =>
            {
                RefreshLuaHeaderBadges();
                OnLuaBufferChanged?.Invoke();
            };
            _inlineLuaEditor.OnStatusNotification += msg => OnStatusNotification?.Invoke(msg);

            var lintCtx = new LuaLintContext
            {
                Kind = ModLuaScriptKind.Card,
                ModId = _record.ModId,
                FieldKeyPrefix = "luaScript",
                ExpectedBaseName = card.cardName ?? string.Empty,
                ActualDiskBaseName = actualBaseName,
                IsCaseMismatch = isCaseMismatch
            };

            _inlineLuaEditor.Bind(
                luaPath,
                luaExists,
                _isReadOnly,
                lintCtx,
                () => ModLuaScaffoldTemplates.BuildCardLuaTemplate(card));

            _inlineLuaHost.Add(_inlineLuaEditor);
            host.Add(_inlineLuaHost);

            UpdateIconVisuals();
        }

        private void RefreshLuaHeaderBadges()
        {
            if (_record == null || _record.Data == null) return;
            _repo.ResolveCardLuaPath(_record.ModId, _record.Data.cardName, out bool luaExists);
            if (_luaStatusBadge != null)
            {
                _luaStatusBadge.text = luaExists ? "Lua 존재" : "Lua 없음";
                _luaStatusBadge.RemoveFromClassList("mce-badge-modonly");
                _luaStatusBadge.RemoveFromClassList("mce-badge-warn");
                _luaStatusBadge.AddToClassList(luaExists ? "mce-badge-modonly" : "mce-badge-warn");
            }
            if (_luaExternalBtn != null)
            {
                _luaExternalBtn.text = luaExists ? "Lua 외부 열기" : "최소 템플릿 Lua 생성";
            }
        }

        private void RegisterIconDropHandlers(VisualElement dropZone)
        {
            dropZone.RegisterCallback<DragUpdatedEvent>(evt =>
            {
                if (_isReadOnly || !CanEditCurrentCardIcon())
                {
                    dropZone.RemoveFromClassList("mce-icon-dropzone--dragover");
                    return;
                }

                if (CardIconAssetService.TryExtractSupportedImagePath(DragAndDrop.paths, out _))
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    dropZone.AddToClassList("mce-icon-dropzone--dragover");
                    evt.StopPropagation();
                }
            });

            dropZone.RegisterCallback<DragLeaveEvent>(_ =>
            {
                dropZone.RemoveFromClassList("mce-icon-dropzone--dragover");
            });

            dropZone.RegisterCallback<DragExitedEvent>(_ =>
            {
                dropZone.RemoveFromClassList("mce-icon-dropzone--dragover");
            });

            dropZone.RegisterCallback<DragPerformEvent>(evt =>
            {
                dropZone.RemoveFromClassList("mce-icon-dropzone--dragover");
                if (_isReadOnly || !CanEditCurrentCardIcon()) return;

                if (CardIconAssetService.TryExtractSupportedImagePath(DragAndDrop.paths, out string droppedPath))
                {
                    DragAndDrop.AcceptDrag();
                    ApplyIconFromSourcePath(droppedPath);
                    evt.StopPropagation();
                }
            });
        }

        private bool CanEditCurrentCardIcon()
        {
            return _record != null &&
                   _record.Data != null &&
                   _repo.GetLayer(_record.ModId) != null &&
                   CardIconPathHelper.IsValidCardIdForIcon(_record.Data.cardName, out _);
        }

        private void HandlePickIconClicked()
        {
            if (_isReadOnly || !CanEditCurrentCardIcon()) return;

            ModLayerInfo layer = _repo.GetLayer(_record.ModId);
            string initialDir = layer != null ? Path.Combine(layer.RootPath, "Icons", "Cards") : string.Empty;
            string selectedPath = CardIconAssetService.PickImageFile(initialDir);
            if (!string.IsNullOrEmpty(selectedPath))
            {
                ApplyIconFromSourcePath(selectedPath);
            }
        }

        private void ApplyIconFromSourcePath(string sourcePath)
        {
            if (_record == null || _record.Data == null) return;
            ModLayerInfo layer = _repo.GetLayer(_record.ModId);
            if (layer == null) return;

            if (!CardIconAssetService.ImportCardIcon(
                _repo.FileSystem,
                layer.RootPath,
                _record.Data.cardName,
                sourcePath,
                _iconLoader,
                out _,
                out string error))
            {
                EditorUtility.DisplayDialog("아이콘 지정 실패", error ?? "아이콘을 저장할 수 없습니다.", "확인");
                return;
            }

            UpdateIconVisuals();
            UpdateCardPreview();
            OnDataModified?.Invoke();
        }

        private void HandleClearIconClicked()
        {
            if (_isReadOnly || !CanEditCurrentCardIcon()) return;
            ModLayerInfo layer = _repo.GetLayer(_record.ModId);
            if (layer == null) return;

            if (!CardIconAssetService.RemoveCardIcon(
                _repo.FileSystem,
                layer.RootPath,
                _record.Data.cardName,
                _iconLoader,
                out _,
                out string error))
            {
                if (!string.IsNullOrEmpty(error))
                {
                    EditorUtility.DisplayDialog("아이콘 해제 실패", error, "확인");
                }
                return;
            }

            UpdateIconVisuals();
            UpdateCardPreview();
            OnDataModified?.Invoke();
        }

        private void UpdateIconVisuals()
        {
            if (_record == null || _record.Data == null) return;

            string cardId = _record.Data.cardName;
            string resolvedPath = _repo.ResolveCardIconPath(_record.ModId, cardId, out bool isFallback);
            Texture2D tex = (_iconLoader != null && !string.IsNullOrEmpty(resolvedPath))
                ? _iconLoader.LoadTexture(resolvedPath)
                : null;

            if (_headerIconImage != null)
            {
                _headerIconImage.image = tex;
                _headerIconImage.tooltip = isFallback
                    ? (string.IsNullOrEmpty(resolvedPath) ? "전용 아이콘 없음" : $"Default.png 폴백 ({resolvedPath})")
                    : resolvedPath;
            }

            ModLayerInfo layer = _repo.GetLayer(_record.ModId);
            bool hasOwnIcon = false;
            if (layer != null && CardIconPathHelper.TryBuildTargetCardIconPath(layer.RootPath, cardId, out string ownPath, out _))
            {
                hasOwnIcon = _repo.FileSystem.FileExists(ownPath);
            }

            if (_clearIconBtn != null)
            {
                _clearIconBtn.SetEnabled(!_isReadOnly && hasOwnIcon);
            }

            if (_headerIconStatusLabel != null)
            {
                string relPath = CardIconPathHelper.BuildRelativeCardIconPath(cardId);
                if (hasOwnIcon)
                {
                    _headerIconStatusLabel.text = $"{_record.ModId}/{relPath}";
                }
                else if (!isFallback && !string.IsNullOrEmpty(resolvedPath))
                {
                    _headerIconStatusLabel.text = $"하위 레이어 아이콘 사용 중 (저장 시 {_record.ModId}/{relPath})";
                }
                else
                {
                    _headerIconStatusLabel.text = $"미지정 (저장 위치: {_record.ModId}/{relPath})";
                }
            }
        }

        private void UpdateCardPreview()
        {
            if (_cardPreview == null || _record == null || _record.Data == null) return;

            string iconPath = _repo.ResolveCardIconPath(_record.ModId, _record.Data.cardName, out bool isFallback);
            Texture2D tex = (_iconLoader != null && !string.IsNullOrEmpty(iconPath))
                ? _iconLoader.LoadTexture(iconPath)
                : null;

            CardPreviewViewModel vm = CardPreviewBuilder.Build(
                _record.Data,
                ShouldShowPlayerOnlyFields(_tabKind),
                iconPath,
                isFallback);

            _cardPreview.Apply(vm, tex);
        }

        private void BuildBasicSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-basic");
            if (fold == null) return;
            fold.Clear();

            CardData card = _record.Data;

            var columns = new VisualElement { name = "basic-two-column-layout" };
            columns.AddToClassList("mce-basic-columns");

            var leftCol = new VisualElement { name = "basic-left-column" };
            leftCol.AddToClassList("mce-basic-left-col");

            var rightCol = new VisualElement { name = "basic-right-column" };
            rightCol.AddToClassList("mce-basic-right-col");

            columns.Add(leftCol);
            columns.Add(rightCol);
            fold.Add(columns);

            if (_record.OverrideMetadata.HasLocalizedNameKey)
            {
                var notice = new Label($"다국어 파일({_record.OverrideMetadata.LocalizedNameSource})에 '{card.cardName}.name' 키가 존재하여 인게임 표시 시 우선 적용됩니다.");
                notice.AddToClassList("mce-notice-box");
                leftCol.Add(notice);
            }

            var displayNameField = new TextField("displayName") { value = card.displayName ?? string.Empty };
            displayNameField.SetEnabled(!_isReadOnly);
            displayNameField.RegisterValueChangedCallback(evt => { card.displayName = string.IsNullOrEmpty(evt.newValue) ? null : evt.newValue; NotifyModified(); });
            leftCol.Add(displayNameField);

            string curType = CardTypeChoices.FirstOrDefault(t => string.Equals(t, card.cardType, StringComparison.OrdinalIgnoreCase)) ?? CardTypeChoices[0];
            var typeDrop = new DropdownField("cardType", CardTypeChoices.ToList(), curType);
            typeDrop.SetEnabled(!_isReadOnly);
            typeDrop.RegisterValueChangedCallback(evt => { card.cardType = evt.newValue; NotifyModified(); });
            leftCol.Add(typeDrop);

            bool showPlayerOnlyFields = ShouldShowPlayerOnlyFields(_tabKind);
            DisplayStyle playerOnlyDisplay = showPlayerOnlyFields ? DisplayStyle.Flex : DisplayStyle.None;

            var rarityEnum = Enum.IsDefined(typeof(ItemRarity), card.rarity) ? card.rarity : ItemRarity.Common;
            var rarityField = new EnumField("rarity", rarityEnum) { name = "field-rarity" };
            rarityField.style.display = playerOnlyDisplay;
            rarityField.SetEnabled(!_isReadOnly);
            rarityField.RegisterValueChangedCallback(evt => { card.rarity = (ItemRarity)evt.newValue; NotifyModified(); });
            leftCol.Add(rarityField);

            var obtainField = new EnumField("obtainSource", card.obtainSource);
            obtainField.SetEnabled(!_isReadOnly);
            obtainField.RegisterValueChangedCallback(evt => { card.obtainSource = (ItemObtainSource)evt.newValue; NotifyModified(); });
            leftCol.Add(obtainField);

            var staminaField = new IntegerField("stamina") { value = card.stamina };
            staminaField.SetEnabled(!_isReadOnly);
            staminaField.RegisterValueChangedCallback(evt => { card.stamina = evt.newValue; NotifyModified(); });
            leftCol.Add(staminaField);

            // 무기군 다중 토글 칩 (적 카드 탭에서는 UI만 숨김, CardData 스키마 값은 보존)
            var weaponLabel = new Label("weaponClasses (다중 선택)") { name = "label-weapon-classes" };
            weaponLabel.AddToClassList("mce-muted");
            weaponLabel.style.display = playerOnlyDisplay;
            leftCol.Add(weaponLabel);

            var weaponRow = new VisualElement { name = "field-weapon-classes" };
            weaponRow.AddToClassList("mce-row-wrap");
            weaponRow.style.display = playerOnlyDisplay;
            if (card.weaponClasses == null) card.weaponClasses = new List<string>();

            List<string> availableWeaponClasses = _repo != null
                ? _repo.GetMergedWeaponClassesUpToMod(_record.ModId)
                : new List<string>(WeaponClassRegistry.GetAllNames());
            for (int i = 0; i < card.weaponClasses.Count; i++)
            {
                string existing = WeaponClassRegistry.NormalizeKey(card.weaponClasses[i]);
                if (!string.IsNullOrEmpty(existing) &&
                    !availableWeaponClasses.Exists(c => string.Equals(c, existing, StringComparison.OrdinalIgnoreCase)))
                {
                    availableWeaponClasses.Add(existing);
                }
            }

            for (int i = 0; i < availableWeaponClasses.Count; i++)
            {
                string wc = availableWeaponClasses[i];
                bool selected = WeaponClassRegistry.ContainsWeaponClass(card.weaponClasses, wc);
                string displayName = _repo != null
                    ? _repo.GetWeaponClassDisplayName(wc)
                    : WeaponClassRegistry.GetDisplayName(wc);
                var chip = new Button { text = $"{wc} ({displayName})" };
                chip.AddToClassList("mce-chip");
                if (selected) chip.AddToClassList("mce-chip--selected");
                chip.SetEnabled(!_isReadOnly);
                chip.clicked += () =>
                {
                    if (_isReadOnly) return;
                    int existingIdx = card.weaponClasses.FindIndex(c => WeaponClassRegistry.AreEqual(c, wc));
                    if (existingIdx >= 0)
                    {
                        card.weaponClasses.RemoveAt(existingIdx);
                        chip.RemoveFromClassList("mce-chip--selected");
                    }
                    else
                    {
                        card.weaponClasses.Add(wc);
                        chip.AddToClassList("mce-chip--selected");
                    }
                    NotifyModified();
                };
                weaponRow.Add(chip);
            }
            leftCol.Add(weaponRow);

            string curIntent = string.IsNullOrWhiteSpace(card.intentType) ? IntentTypeChoices[0] : card.intentType;
            if (!IntentTypeChoices.Contains(curIntent)) curIntent = IntentTypeChoices[0];
            var intentDrop = new DropdownField("intentType", IntentTypeChoices.ToList(), curIntent);
            intentDrop.SetEnabled(!_isReadOnly);
            intentDrop.RegisterValueChangedCallback(evt =>
            {
                card.intentType = evt.newValue == IntentTypeChoices[0] ? null : evt.newValue;
                NotifyModified();
            });
            leftCol.Add(intentDrop);

            var frenzyToggle = new Toggle("consumesFrenzy") { value = card.consumesFrenzy };
            frenzyToggle.SetEnabled(!_isReadOnly);
            frenzyToggle.RegisterValueChangedCallback(evt => { card.consumesFrenzy = evt.newValue; NotifyModified(); });
            leftCol.Add(frenzyToggle);

            if (_record.OverrideMetadata.HasLocalizedDescKey)
            {
                var descNotice = new Label($"다국어 파일({_record.OverrideMetadata.LocalizedDescSource})에 '{card.cardName}.desc' 키가 존재하여 인게임 표시 시 우선 적용됩니다.");
                descNotice.AddToClassList("mce-notice-box");
                leftCol.Add(descNotice);
            }

            var descField = new TextField("description") { value = card.description ?? string.Empty, multiline = true };
            descField.style.minHeight = 56;
            descField.SetEnabled(!_isReadOnly);
            descField.RegisterValueChangedCallback(evt => { card.description = evt.newValue; NotifyModified(); });
            leftCol.Add(descField);

            var tokenHint = new Label("토큰 힌트: {baseValues키}  |  [effect.<id>]  |  [keyword.<id>]  |  [cardtag.<id>]");
            tokenHint.AddToClassList("mce-muted");
            leftCol.Add(tokenHint);

            // 우측 2컬럼: 실시간 경량 모의 카드 프리뷰
            var previewHeader = new Label("카드 미리보기");
            previewHeader.AddToClassList("mce-section-header");
            previewHeader.style.marginBottom = 2;
            rightCol.Add(previewHeader);

            _cardPreview = new CardPreviewElement();
            rightCol.Add(_cardPreview);

            UpdateCardPreview();
        }

        private void BuildVfxSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-vfx");
            if (fold == null) return;
            fold.Clear();

            CardData card = _record.Data;

            var presetChoices = new List<string> { AutoVfxChoice };
            IReadOnlyList<string> registeredPresets = CombatVFXPresetRegistry.GetAllNames();
            for (int i = 0; i < registeredPresets.Count; i++)
            {
                presetChoices.Add(registeredPresets[i]);
            }

            int initialIndex = 0;
            if (!string.IsNullOrWhiteSpace(card.vfxPreset) &&
                CombatVFXPresetUtility.TryParsePreset(card.vfxPreset, out int parsedPresetId))
            {
                string canonicalKey = CombatVFXPresetRegistry.GetName(parsedPresetId);
                initialIndex = presetChoices.IndexOf(canonicalKey);
                if (initialIndex < 0) initialIndex = 0;
            }

            var inferredLabel = new Label();
            inferredLabel.AddToClassList("mce-muted");

            int ComputeAutoInferredPresetId()
            {
                string saved = card.vfxPreset;
                card.vfxPreset = null;
                int inferred = card.ResolveEffectiveVfxPresetId();
                card.vfxPreset = saved;
                return inferred;
            }

            void UpdateInferredHint()
            {
                int autoPresetId = ComputeAutoInferredPresetId();
                inferredLabel.text = $"미지정 시 자동 추론 결과: {CombatVFXPresetRegistry.GetName(autoPresetId)}";
            }

            var presetDrop = new DropdownField($"vfxPreset ({presetChoices.Count}항목)", presetChoices, initialIndex);
            presetDrop.SetEnabled(!_isReadOnly);
            presetDrop.RegisterValueChangedCallback(evt =>
            {
                card.vfxPreset = evt.newValue == AutoVfxChoice ? null : evt.newValue;
                UpdateInferredHint();
                NotifyModified();
            });
            fold.Add(presetDrop);
            fold.Add(inferredLabel);
            UpdateInferredHint();

            // vfxColor 텍스트 + ColorField 양방향 동기화 + 기본색 리셋
            var colorRow = new VisualElement();
            colorRow.AddToClassList("mce-row");
            var colorTextField = new TextField("vfxColor (#RRGGBB)") { value = card.vfxColor ?? string.Empty };
            colorTextField.style.flexGrow = 1;
            colorTextField.SetEnabled(!_isReadOnly);

            Color initColor = CombatVFXPresetUtility.TryParseColor(card.vfxColor, out Color parsedCol)
                ? parsedCol
                : CombatVFXPresetUtility.GetDefaultColor(card.ResolveEffectiveVfxPresetId());

            var colorField = new ColorField { value = initColor, style = { width = 90, marginLeft = 6 } };
            colorField.SetEnabled(!_isReadOnly);

            bool syncingColor = false;
            colorTextField.RegisterValueChangedCallback(evt =>
            {
                if (syncingColor) return;
                syncingColor = true;
                card.vfxColor = string.IsNullOrWhiteSpace(evt.newValue) ? null : evt.newValue.Trim();
                if (CombatVFXPresetUtility.TryParseColor(card.vfxColor, out Color c))
                {
                    colorField.SetValueWithoutNotify(c);
                }
                syncingColor = false;
                NotifyModified();
            });

            colorField.RegisterValueChangedCallback(evt =>
            {
                if (syncingColor) return;
                syncingColor = true;
                string hex = "#" + ColorUtility.ToHtmlStringRGB(evt.newValue);
                card.vfxColor = hex;
                colorTextField.SetValueWithoutNotify(hex);
                syncingColor = false;
                NotifyModified();
            });

            var resetColorBtn = new Button(() =>
            {
                if (_isReadOnly) return;
                Color defaultCol = CombatVFXPresetUtility.GetDefaultColor(card.ResolveEffectiveVfxPresetId());
                syncingColor = true;
                card.vfxColor = null;
                colorTextField.SetValueWithoutNotify(string.Empty);
                colorField.SetValueWithoutNotify(defaultCol);
                syncingColor = false;
                NotifyModified();
            })
            { text = "기본색 리셋" };
            resetColorBtn.SetEnabled(!_isReadOnly);
            resetColorBtn.style.marginLeft = 6;

            colorRow.Add(colorTextField);
            colorRow.Add(colorField);
            colorRow.Add(resetColorBtn);
            fold.Add(colorRow);
        }

        private void BuildTargetingSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-targeting");
            if (fold == null) return;
            fold.Clear();

            CardData card = _record.Data;

            string canonicalName = card.parsedTargetType.ToString();
            if (!string.IsNullOrWhiteSpace(card.targetType) &&
                !string.Equals(card.targetType, canonicalName, StringComparison.Ordinal))
            {
                var legacyRow = new VisualElement();
                legacyRow.AddToClassList("mce-notice-box");
                legacyRow.style.flexDirection = FlexDirection.Row;
                legacyRow.style.alignItems = Align.Center;
                legacyRow.Add(new Label($"레거시 targetType '{card.targetType}' 감지됨 → 표준명 '{canonicalName}' 권장") { style = { flexGrow = 1 } });
                var normalizeBtn = new Button(() =>
                {
                    if (_isReadOnly) return;
                    card.targetType = canonicalName;
                    legacyRow.style.display = DisplayStyle.None;
                    NotifyModified();
                })
                { text = "표준명 정규화" };
                normalizeBtn.SetEnabled(!_isReadOnly);
                legacyRow.Add(normalizeBtn);
                fold.Add(legacyRow);
            }

            var targetEnumField = new EnumField("targetType", card.parsedTargetType);
            targetEnumField.SetEnabled(!_isReadOnly);
            targetEnumField.RegisterValueChangedCallback(evt =>
            {
                card.targetType = evt.newValue.ToString();
                NotifyModified();
            });
            fold.Add(targetEnumField);

            AddIntField(fold, "targetMinDistance", card.targetMinDistance, v => card.targetMinDistance = v);
            AddIntField(fold, "targetMaxDistance", card.targetMaxDistance, v => card.targetMaxDistance = v);
            AddIntField(fold, "targetCount", card.targetCount, v => card.targetCount = v);
            AddIntField(fold, "minTargetCount", card.minTargetCount, v => card.minTargetCount = v);
            AddToggle(fold, "allowDuplicateTarget", card.allowDuplicateTarget, v => card.allowDuplicateTarget = v);
            AddToggle(fold, "isPiercing", card.isPiercing, v => card.isPiercing = v);
            AddToggle(fold, "ignoreObstacles", card.ignoreObstacles, v => card.ignoreObstacles = v);

            var previewBox = new VisualElement();
            previewBox.AddToClassList("mce-range-preview-box");
            _rangeSummaryHeader = new Label();
            _rangeSummaryHeader.AddToClassList("mce-range-preview-header");
            _rangeSummaryBody = new Label();
            _rangeSummaryBody.AddToClassList("mce-range-preview-body");
            previewBox.Add(_rangeSummaryHeader);
            previewBox.Add(_rangeSummaryBody);
            fold.Add(previewBox);

            UpdateRangeSummary();
        }

        private void UpdateRangeSummary()
        {
            if (_rangeSummaryHeader == null || _rangeSummaryBody == null || _record == null || _record.Data == null) return;

            if (CardRangeSummaryFormatter.HasUnplayableDefaultTag(_record.Data))
            {
                _rangeSummaryHeader.text = "사거리 · 범위 (숨김)";
                _rangeSummaryBody.text = "Unplayable 태그 보유로 인게임 툴팁에서 사거리 요약이 표시되지 않습니다.";
                return;
            }

            if (CardRangeSummaryFormatter.TryFormat(_record.Data, out string header, out string body))
            {
                _rangeSummaryHeader.text = header;
                _rangeSummaryBody.text = body;
            }
            else
            {
                _rangeSummaryHeader.text = "사거리 · 범위";
                _rangeSummaryBody.text = "(표시할 요약 없음)";
            }
        }

        private void BuildValuesAndTagsSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-values-tags");
            if (fold == null) return;
            fold.Clear();

            CardData card = _record.Data;
            if (card.baseValues == null) card.baseValues = new Dictionary<string, float>();
            if (card.defaultTags == null) card.defaultTags = new List<string>();

            var baseValuesElement = new KeyValueFloatListElement("baseValues", CommonStatPresets);
            baseValuesElement.Bind(card.baseValues, _isReadOnly);
            baseValuesElement.OnChanged += NotifyModified;
            fold.Add(baseValuesElement);

            var tagHeader = new Label("defaultTags");
            tagHeader.AddToClassList("mce-section-header");
            tagHeader.style.marginTop = 8;
            fold.Add(tagHeader);

            if (string.Equals(_record.ModId, ModWorkspaceRepository.CoreModId, StringComparison.Ordinal))
            {
                var coreNote = new Label("Core 모드에서는 Scripts/CardTags/*.lua에 실존하는 태그만 허용됩니다(저장 시 Error 차단).");
                coreNote.AddToClassList("mce-muted");
                fold.Add(coreNote);
            }

            var tagChipsRow = new VisualElement();
            tagChipsRow.AddToClassList("mce-row-wrap");

            HashSet<string> knownTags = _repo.GetMergedCardTagsUpToMod(_record.ModId);
            var displayTags = new HashSet<string>(knownTags, StringComparer.OrdinalIgnoreCase);
            foreach (string t in card.defaultTags)
            {
                if (!string.IsNullOrEmpty(t)) displayTags.Add(t);
            }

            void RebuildTagChips()
            {
                tagChipsRow.Clear();
                foreach (string tag in displayTags.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                {
                    bool hasTag = card.defaultTags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
                    bool existsInLua = knownTags.Contains(tag);
                    var chip = new Button { text = existsInLua ? tag : $"{tag} (!)" };
                    chip.AddToClassList("mce-chip");
                    if (hasTag) chip.AddToClassList("mce-chip--selected");
                    chip.SetEnabled(!_isReadOnly);
                    chip.clicked += () =>
                    {
                        if (_isReadOnly) return;
                        int idx = card.defaultTags.FindIndex(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0) card.defaultTags.RemoveAt(idx);
                        else card.defaultTags.Add(tag);
                        RebuildTagChips();
                        NotifyModified();
                    };
                    tagChipsRow.Add(chip);
                }
            }
            RebuildTagChips();
            fold.Add(tagChipsRow);

            var customTagRow = new VisualElement();
            customTagRow.AddToClassList("mce-row");
            var customTagField = new TextField("커스텀 태그") { style = { flexGrow = 1 } };
            customTagField.SetEnabled(!_isReadOnly);
            var addTagBtn = new Button(() =>
            {
                if (_isReadOnly) return;
                string tag = (customTagField.value ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(tag)) return;
                if (!card.defaultTags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
                {
                    card.defaultTags.Add(tag);
                }
                displayTags.Add(tag);
                customTagField.value = string.Empty;
                RebuildTagChips();
                NotifyModified();
            })
            { text = "추가" };
            addTagBtn.SetEnabled(!_isReadOnly);
            customTagRow.Add(customTagField);
            customTagRow.Add(addTagBtn);
            fold.Add(customTagRow);
        }

        private void BuildAoESection()
        {
            Foldout fold = _root.Q<Foldout>("fold-aoe");
            if (fold == null) return;
            fold.Clear();

            CardData card = _record.Data;
            if (card.additionalEffectAreaList == null) card.additionalEffectAreaList = new List<EffectArea>();

            var addBtn = new Button(() =>
            {
                if (_isReadOnly) return;
                card.additionalEffectAreaList.Add(new EffectArea { areaType = "HexFill", distance = 1 });
                RebuildAreaList();
                NotifyModified();
            })
            { text = "+ EffectArea 추가" };
            addBtn.SetEnabled(!_isReadOnly);
            fold.Add(addBtn);

            _areaListContainer = new VisualElement();
            _areaListContainer.style.marginTop = 4;
            fold.Add(_areaListContainer);

            _hexPreview = new HexAoEPreviewElement();
            _hexPreview.OnPatternEdited += () =>
            {
                RebuildAreaList();
                NotifyModified();
            };
            fold.Add(_hexPreview);

            RebuildAreaList();
            _hexPreview.Bind(card);
        }

        private void RebuildAreaList()
        {
            if (_areaListContainer == null || _record == null || _record.Data == null) return;
            _areaListContainer.Clear();

            List<EffectArea> areas = _record.Data.additionalEffectAreaList;
            if (areas == null || areas.Count == 0)
            {
                var empty = new Label("(추가 범위 없음 — 기본 타깃팅 규칙 적용)");
                empty.AddToClassList("mce-muted");
                _areaListContainer.Add(empty);
                return;
            }

            for (int i = 0; i < areas.Count; i++)
            {
                int idx = i;
                EffectArea area = areas[i];
                if (area == null) continue;

                var box = new VisualElement();
                box.AddToClassList("mce-subcard");

                var row = new VisualElement();
                row.AddToClassList("mce-row-wrap");

                string curType = AreaTypeChoices.Contains(area.areaType) ? area.areaType : AreaTypeChoices[0];
                var typeDrop = new DropdownField("areaType", AreaTypeChoices.ToList(), curType) { style = { minWidth = 190, marginRight = 6 } };
                typeDrop.SetEnabled(!_isReadOnly);
                typeDrop.RegisterValueChangedCallback(evt =>
                {
                    area.areaType = evt.newValue;
                    if (string.Equals(evt.newValue, "Pattern", StringComparison.Ordinal) && area.pattern == null)
                    {
                        area.pattern = new List<string>();
                    }
                    RebuildAreaList();
                    NotifyModified();
                });

                var distField = new IntegerField("distance") { value = area.distance, style = { width = 100, marginRight = 6 } };
                distField.SetEnabled(!_isReadOnly);
                distField.RegisterValueChangedCallback(evt => { area.distance = evt.newValue; NotifyModified(); });

                var widthField = new IntegerField("width") { value = area.width, style = { width = 90, marginRight = 6 } };
                widthField.SetEnabled(!_isReadOnly);
                widthField.RegisterValueChangedCallback(evt => { area.width = evt.newValue; NotifyModified(); });

                var pierceToggle = new Toggle("piercing") { value = area.isPiercing, style = { marginRight = 6 } };
                pierceToggle.SetEnabled(!_isReadOnly);
                pierceToggle.RegisterValueChangedCallback(evt => { area.isPiercing = evt.newValue; NotifyModified(); });

                var ignoreObsToggle = new Toggle("ignoreObs") { value = area.ignoreObstacles, style = { marginRight = 6 } };
                ignoreObsToggle.SetEnabled(!_isReadOnly);
                ignoreObsToggle.RegisterValueChangedCallback(evt => { area.ignoreObstacles = evt.newValue; NotifyModified(); });

                var delBtn = new Button(() =>
                {
                    if (_isReadOnly) return;
                    areas.RemoveAt(idx);
                    RebuildAreaList();
                    NotifyModified();
                })
                { text = "삭제" };
                delBtn.AddToClassList("mce-danger-btn");
                delBtn.SetEnabled(!_isReadOnly);

                row.Add(typeDrop);
                row.Add(distField);
                row.Add(widthField);
                row.Add(pierceToggle);
                row.Add(ignoreObsToggle);
                row.Add(delBtn);
                box.Add(row);

                if (string.Equals(area.areaType, "Pattern", StringComparison.Ordinal))
                {
                    if (area.pattern == null) area.pattern = new List<string>();
                    var patternField = new TextField("pattern (\"dq, dr\" 세미콜론 구분)")
                    {
                        value = string.Join("; ", area.pattern)
                    };
                    patternField.SetEnabled(!_isReadOnly);
                    patternField.RegisterValueChangedCallback(evt =>
                    {
                        area.pattern.Clear();
                        string[] entries = (evt.newValue ?? string.Empty).Split(';');
                        for (int e = 0; e < entries.Length; e++)
                        {
                            string trimmed = entries[e].Trim();
                            if (!string.IsNullOrEmpty(trimmed)) area.pattern.Add(trimmed);
                        }
                        NotifyModified();
                    });
                    box.Add(patternField);
                }

                _areaListContainer.Add(box);
            }
        }

        private void BuildSpecialUpgradesSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-special-upgrades");
            if (fold == null) return;

            _specialUpgradesCtrl = new SpecialUpgradesSectionController(fold.contentContainer);
            _specialUpgradesCtrl.OnChanged += NotifyModified;
            _specialUpgradesCtrl.Bind(_record.Data, _isReadOnly);
        }

        private void BuildUpgradePreviewSection()
        {
            Foldout fold = _root.Q<Foldout>("fold-upgrade-preview");
            if (fold == null) return;

            _upgradePreviewCtrl = new UpgradeMatchPreviewController(fold.contentContainer);
            _upgradePreviewCtrl.Bind(_record.Data, _repo.GetMergedCardUpgradesUpToActiveMod());
        }

        private void AddIntField(VisualElement parent, string label, int value, Action<int> setter)
        {
            var f = new IntegerField(label) { value = value };
            f.SetEnabled(!_isReadOnly);
            f.RegisterValueChangedCallback(evt => { setter(evt.newValue); NotifyModified(); });
            parent.Add(f);
        }

        private void AddToggle(VisualElement parent, string label, bool value, Action<bool> setter)
        {
            var t = new Toggle(label) { value = value };
            t.SetEnabled(!_isReadOnly);
            t.RegisterValueChangedCallback(evt => { setter(evt.newValue); NotifyModified(); });
            parent.Add(t);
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
