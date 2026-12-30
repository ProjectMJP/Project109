using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameItem.Types;
using Project109.ModContentEditor.Core.Preview;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.Core.Yaml;
using Project109.ModContentEditor.UI.Controllers;
using Project109.ModContentEditor.UI.Controls;
using Project109.ModContentEditor.Unity;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI
{
    /// <summary>
    /// Project109 플레이어 카드 / 적 카드 / 유닛 통합 모드 콘텐츠 편집기 EditorWindow입니다.
    /// 메뉴 진입점: Tools/Project109/Mod Content Editor
    /// </summary>
    public sealed class ModContentEditorWindow : EditorWindow
    {
        private enum EditorTab
        {
            PlayerCards,
            EnemyCards,
            Units,
            Dialogues,
            NarrativeFlags,
            DialogueRoutes
        }

        private const string WindowUxmlPath = "Assets/Editor/ModContentEditor/UI/Assets/ModContentEditorWindow.uxml";
        private const string WindowUssPath = "Assets/Editor/ModContentEditor/UI/Assets/ModContentEditor.uss";

        private ModWorkspaceRepository _repo;
        private ModContentValidator _validator;
        private AddressablePrefabValidator _prefabValidator;
        private EditorIconPreviewLoader _iconLoader;
        private UnityEditorModFileSystem _fs;

        private EditorTab _activeTab = EditorTab.PlayerCards;
        private readonly CardListFilterState _filterState = new CardListFilterState();
        private readonly List<object> _filteredItems = new List<object>();
        private ModRecord<CardData> _selectedCard;
        private ModRecord<NPCUnitData> _selectedUnit;
        private ModRecord<DialogueData> _selectedDialogue;
        private ModRecord<NarrativeFlagData> _selectedFlag;
        private ModRecord<DialogueRouteData> _selectedRoute;

        private readonly List<string> _weaponClassFilterValues = new List<string>();
        private readonly List<ItemRarity?> _rarityFilterValues = new List<ItemRarity?>();
        private readonly List<string> _cardTypeFilterValues = new List<string>();

        private DropdownField _modSelector;
        private Toggle _showInheritedToggle;
        private Toggle _createLuaOnSaveToggle;
        private Toggle _showTestOnlyToggle;
        private Toggle _dirtyOnlyToggle;
        private TextField _searchField;
        private Button _resetFiltersBtn;
        private VisualElement _playerCardFiltersContainer;
        private DropdownField _weaponClassFilterDropdown;
        private DropdownField _rarityFilterDropdown;
        private DropdownField _cardTypeFilterDropdown;
        private Label _listCountLabel;
        private ListView _listView;
        private ScrollView _inspectorScroll;
        private VisualElement _inspectorContainer;
        private VisualElement _dialoguePaneHost;
        private Button _tabPlayerBtn;
        private Button _tabEnemyBtn;
        private Button _tabUnitBtn;
        private Button _tabDialogueBtn;
        private Button _tabNarrativeFlagBtn;
        private Button _tabDialogueRouteBtn;

        private ValidationBarController _validationBar;
        private CardEditorPaneController _cardPane;
        private UnitEditorPaneController _unitPane;
        private DialogueEditorPaneController _dialoguePane;
        private NarrativeFlagEditorPaneController _flagPane;
        private DialogueRouteEditorPaneController _routePane;

        private bool _isPromptingExternalChange;

        [MenuItem("Tools/Project109/Mod Content Editor")]
        public static void OpenWindow()
        {
            ModContentEditorWindow win = GetWindow<ModContentEditorWindow>();
            win.titleContent = new GUIContent("Mod Content Editor");
            win.minSize = new Vector2(980, 620);
            win.Show();
        }

        public void CreateGUI()
        {
            InitializeServices();

            VisualElement root = rootVisualElement;
            root.Clear();

            VisualTreeAsset uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(WindowUxmlPath);
            if (uxml != null)
            {
                uxml.CloneTree(root);
            }

            StyleSheet uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(WindowUssPath);
            if (uss != null)
            {
                root.styleSheets.Add(uss);
            }

            BindElements(root);
            RegisterShortcuts(root);
            ReloadWorkspace(preserveSelection: false);
        }

        private void OnFocus()
        {
            if (_repo == null || _isPromptingExternalChange) return;

            bool externalChanged = false;
            if (_selectedCard != null && _repo.HasExternalFileModification(_selectedCard))
            {
                externalChanged = true;
            }
            else if (_selectedUnit != null && _repo.HasExternalFileModification(_selectedUnit))
            {
                externalChanged = true;
            }
            else if (_selectedDialogue != null && _repo.HasExternalFileModification(_selectedDialogue))
            {
                externalChanged = true;
            }
            else if (_selectedFlag != null && _repo.HasExternalFileModification(_selectedFlag))
            {
                externalChanged = true;
            }
            else if (_selectedRoute != null && _repo.HasExternalFileModification(_selectedRoute))
            {
                externalChanged = true;
            }

            if (externalChanged)
            {
                _isPromptingExternalChange = true;
                try
                {
                    if (EditorUtility.DisplayDialog(
                        "외부 파일 수정 감지",
                        "현재 편집 중인 YAML 파일이 외부에서 수정되었습니다. 디스크의 최신 내용을 다시 불러오시겠습니까?",
                        "다시 불러오기",
                        "현재 상태 유지"))
                    {
                        ReloadWorkspace(preserveSelection: true);
                    }
                }
                finally
                {
                    _isPromptingExternalChange = false;
                }
            }

            // 인라인 Lua 편집기 외부 변경 감지 (미수정 버퍼는 자동 리로드, 편집 중 버퍼는 충돌 배너 표시)
            bool luaExternalConflict = false;
            if (_selectedCard != null && _cardPane != null) luaExternalConflict = _cardPane.CheckExternalLuaModification();
            else if (_selectedUnit != null && _unitPane != null) luaExternalConflict = _unitPane.CheckExternalLuaModification();
            else if (_selectedDialogue != null && _dialoguePane != null) luaExternalConflict = _dialoguePane.CheckExternalLuaModification();
            else if (_selectedRoute != null && _routePane != null) luaExternalConflict = _routePane.CheckExternalLuaModification();

            if (luaExternalConflict)
            {
                ShowNotification(new GUIContent("편집 중인 Lua 파일이 외부에서 변경되었습니다. 인라인 배너를 확인하세요."));
            }
            else if (_validationBar != null)
            {
                RunValidationOnSelected();
            }
        }

        private void OnDisable()
        {
            if (_dialoguePane != null)
            {
                _dialoguePane.Dispose();
            }
            if (_iconLoader != null)
            {
                _iconLoader.Dispose();
                _iconLoader = null;
            }
        }

        private void OnDestroy()
        {
            if (_dialoguePane != null)
            {
                _dialoguePane.Dispose();
                _dialoguePane = null;
            }
            if (_iconLoader != null)
            {
                _iconLoader.Dispose();
                _iconLoader = null;
            }
        }

        public override void SaveChanges()
        {
            if (TrySaveModifiedRecords())
            {
                base.SaveChanges();
            }
        }

        public override void DiscardChanges()
        {
            ReloadWorkspace(preserveSelection: true);
            base.DiscardChanges();
        }

        private void InitializeServices()
        {
            if (_fs == null) _fs = new UnityEditorModFileSystem();
            if (_iconLoader == null) _iconLoader = new EditorIconPreviewLoader();
            if (_prefabValidator == null) _prefabValidator = new AddressablePrefabValidator();
            if (_repo == null) _repo = new ModWorkspaceRepository(_fs, new YamlDotNetDocumentStore());
            if (_validator == null) _validator = new ModContentValidator(_repo, _prefabValidator);
        }

        private void BindElements(VisualElement root)
        {
            _modSelector = root.Q<DropdownField>("mod-selector");
            _showInheritedToggle = root.Q<Toggle>("toggle-show-inherited");
            _createLuaOnSaveToggle = root.Q<Toggle>("toggle-create-lua-on-save");
            _showTestOnlyToggle = root.Q<Toggle>("toggle-show-testonly");
            _dirtyOnlyToggle = root.Q<Toggle>("toggle-dirty-only");
            _searchField = root.Q<TextField>("search-field");
            _resetFiltersBtn = root.Q<Button>("btn-reset-filters");
            _playerCardFiltersContainer = root.Q("player-card-filters");
            _weaponClassFilterDropdown = root.Q<DropdownField>("filter-weapon-class");
            _rarityFilterDropdown = root.Q<DropdownField>("filter-rarity");
            _cardTypeFilterDropdown = root.Q<DropdownField>("filter-card-type");
            _listCountLabel = root.Q<Label>("list-count-label");
            _listView = root.Q<ListView>("item-list-view");
            _inspectorScroll = root.Q<ScrollView>("inspector-scroll");
            _inspectorContainer = root.Q("inspector-container");
            _dialoguePaneHost = root.Q("dialogue-pane-host");

            _tabPlayerBtn = root.Q<Button>("tab-player-cards");
            _tabEnemyBtn = root.Q<Button>("tab-enemy-cards");
            _tabUnitBtn = root.Q<Button>("tab-units");
            _tabDialogueBtn = root.Q<Button>("tab-dialogues");
            _tabNarrativeFlagBtn = root.Q<Button>("tab-narrative-flags");
            _tabDialogueRouteBtn = root.Q<Button>("tab-dialogue-routes");

            VisualElement valContainer = root.Q("validation-bar-container");
            if (valContainer != null)
            {
                _validationBar = new ValidationBarController(valContainer);
                _validationBar.OnFieldFocusRequested += HandleValidationFieldFocus;
            }

            _cardPane = new CardEditorPaneController(_repo, _iconLoader, _validator.LuaLinter);
            _cardPane.OnDataModified += HandleActiveRecordModified;
            _cardPane.OnLuaBufferChanged += HandleLuaBufferChanged;
            _cardPane.OnStatusNotification += msg => ShowNotification(new GUIContent(msg));
            _cardPane.OnRequestRename += OpenRenameModal;
            _cardPane.OnRequestCreateOverride += CreateOverrideForSelected;
            _cardPane.OnRequestRevertOverride += RevertOverrideForSelected;
            _cardPane.OnRequestCreateOrOpenLua += CreateOrOpenLuaForSelectedCard;

            _unitPane = new UnitEditorPaneController(_repo, _prefabValidator, _validator.LuaLinter);
            _unitPane.OnDataModified += HandleActiveRecordModified;
            _unitPane.OnLuaBufferChanged += HandleLuaBufferChanged;
            _unitPane.OnStatusNotification += msg => ShowNotification(new GUIContent(msg));
            _unitPane.OnRequestRename += OpenRenameModal;
            _unitPane.OnRequestCreateOverride += CreateOverrideForSelected;
            _unitPane.OnRequestRevertOverride += RevertOverrideForSelected;
            _unitPane.OnRequestCreateOrOpenLua += CreateOrOpenLuaForSelectedUnit;
            _unitPane.OnJumpToCardRequested += JumpToCardById;

            _dialoguePane = new DialogueEditorPaneController(_repo, _validator.LuaLinter);
            _dialoguePane.OnDataModified += HandleActiveRecordModified;
            _dialoguePane.OnLuaBufferChanged += HandleLuaBufferChanged;
            _dialoguePane.OnRequestCreateOverride += CreateOverrideForSelected;
            _dialoguePane.OnRequestRevertOverride += RevertOverrideForSelected;
            _dialoguePane.OnStatusNotification += msg => ShowNotification(new GUIContent(msg));
            _dialoguePane.OnRequestJumpToDialogueAndPreview += JumpToDialogueAndPreview;
            if (_dialoguePaneHost != null)
            {
                _dialoguePaneHost.Clear();
                _dialoguePaneHost.Add(_dialoguePane.Root);
            }

            _flagPane = new NarrativeFlagEditorPaneController(_repo);
            _flagPane.OnDataModified += HandleActiveRecordModified;
            _flagPane.OnRequestCreateOverride += CreateOverrideForSelected;
            _flagPane.OnRequestRevertOverride += RevertOverrideForSelected;

            _routePane = new DialogueRouteEditorPaneController(_repo, _validator.LuaLinter);
            _routePane.OnDataModified += HandleActiveRecordModified;
            _routePane.OnLuaBufferChanged += HandleLuaBufferChanged;
            _routePane.OnRequestCreateOverride += CreateOverrideForSelected;
            _routePane.OnRequestRevertOverride += RevertOverrideForSelected;
            _routePane.OnJumpToDialogueRequested += dlgId => JumpToDialogueAndPreview(dlgId, null, openPreview: false);
            _routePane.OnStatusNotification += msg => ShowNotification(new GUIContent(msg));

            if (_modSelector != null)
            {
                _modSelector.RegisterValueChangedCallback(evt =>
                {
                    if (string.IsNullOrEmpty(evt.newValue)) return;
                    if (string.Equals(_repo.ActiveModId, evt.newValue, StringComparison.Ordinal)) return;
                    _repo.SetActiveMod(evt.newValue);
                    RefreshWeaponClassFilterDropdownChoices();
                    RefreshListAndInspector(preserveSelection: false);
                });
            }

            Button newModBtn = root.Q<Button>("btn-new-mod");
            if (newModBtn != null) newModBtn.clicked += CreateNewUserModPrompt;

            Button reloadBtn = root.Q<Button>("btn-reload");
            if (reloadBtn != null) reloadBtn.clicked += () => ReloadWorkspace(preserveSelection: true);

            Button saveBtn = root.Q<Button>("btn-save-modified");
            if (saveBtn != null) saveBtn.clicked += () => TrySaveModifiedRecords();

            InitializeFilterDropdowns();

            if (_showInheritedToggle != null) _showInheritedToggle.RegisterValueChangedCallback(_ => RefreshListAndInspector(preserveSelection: true));
            if (_showTestOnlyToggle != null) _showTestOnlyToggle.RegisterValueChangedCallback(evt =>
            {
                _filterState.ShowTestOnly = evt.newValue;
                RefreshListAndInspector(preserveSelection: true);
            });
            if (_dirtyOnlyToggle != null) _dirtyOnlyToggle.RegisterValueChangedCallback(evt =>
            {
                _filterState.DirtyOnly = evt.newValue;
                RefreshListAndInspector(preserveSelection: true);
            });
            if (_searchField != null) _searchField.RegisterValueChangedCallback(evt =>
            {
                _filterState.SearchQuery = evt.newValue ?? string.Empty;
                RefreshListAndInspector(preserveSelection: true);
            });
            if (_resetFiltersBtn != null) _resetFiltersBtn.clicked += ResetFilters;

            UpdateFilterVisibility();
            UpdateResetFilterButtonState();

            if (_tabPlayerBtn != null) _tabPlayerBtn.clicked += () => SwitchTab(EditorTab.PlayerCards);
            if (_tabEnemyBtn != null) _tabEnemyBtn.clicked += () => SwitchTab(EditorTab.EnemyCards);
            if (_tabUnitBtn != null) _tabUnitBtn.clicked += () => SwitchTab(EditorTab.Units);
            if (_tabDialogueBtn != null) _tabDialogueBtn.clicked += () => SwitchTab(EditorTab.Dialogues);
            if (_tabNarrativeFlagBtn != null) _tabNarrativeFlagBtn.clicked += () => SwitchTab(EditorTab.NarrativeFlags);
            if (_tabDialogueRouteBtn != null) _tabDialogueRouteBtn.clicked += () => SwitchTab(EditorTab.DialogueRoutes);

            Button newItemBtn = root.Q<Button>("btn-new-item");
            if (newItemBtn != null) newItemBtn.clicked += CreateNewItemPrompt;

            Button dupItemBtn = root.Q<Button>("btn-duplicate-item");
            if (dupItemBtn != null) dupItemBtn.clicked += DuplicateSelectedItemPrompt;

            Button delItemBtn = root.Q<Button>("btn-delete-item");
            if (delItemBtn != null) delItemBtn.clicked += DeleteSelectedItemPrompt;

            if (_listView != null)
            {
                _listView.makeItem = MakeListItem;
                _listView.bindItem = BindListItem;
                _listView.selectionType = SelectionType.Single;
                _listView.selectionChanged += HandleListSelectionChanged;
            }
        }

        private void RegisterShortcuts(VisualElement root)
        {
            root.RegisterCallback<KeyDownEvent>(evt =>
            {
                if ((evt.ctrlKey || evt.commandKey) && evt.keyCode == KeyCode.S)
                {
                    TrySaveModifiedRecords();
                    evt.StopPropagation();
                }
            });
        }

        private void ReloadWorkspace(bool preserveSelection)
        {
            string prevMod = _repo.ActiveModId;
            _prefabValidator.Refresh();
            _iconLoader.Clear();
            _repo.LoadAll(UnityModEnvironment.CoreModRoot, UnityModEnvironment.UserModsRoot, prevMod);

            RefreshModSelector();
            RefreshWeaponClassFilterDropdownChoices();
            RefreshListAndInspector(preserveSelection);
            UpdateUnsavedState();
        }

        private void RefreshModSelector()
        {
            if (_modSelector == null) return;
            var modChoices = _repo.Layers.Select(l => l.ModId).ToList();
            if (modChoices.Count == 0) modChoices.Add(ModWorkspaceRepository.CoreModId);
            _modSelector.choices = modChoices;
            _modSelector.SetValueWithoutNotify(_repo.ActiveModId);
        }

        private void SwitchTab(EditorTab tab)
        {
            if (_activeTab == EditorTab.Dialogues && tab != EditorTab.Dialogues)
            {
                _dialoguePane?.PausePreview();
            }

            _activeTab = tab;
            UpdateTabVisuals();
            UpdateFilterVisibility();
            // 저장 시 누락 Lua 자동 생성 기본값: 카드 ON / 유닛·대화 OFF
            if (_createLuaOnSaveToggle != null)
            {
                _createLuaOnSaveToggle.SetValueWithoutNotify(tab == EditorTab.PlayerCards || tab == EditorTab.EnemyCards);
            }
            RefreshListAndInspector(preserveSelection: false);
        }

        private void UpdateTabVisuals()
        {
            _tabPlayerBtn?.EnableInClassList("mce-tab-button--active", _activeTab == EditorTab.PlayerCards);
            _tabEnemyBtn?.EnableInClassList("mce-tab-button--active", _activeTab == EditorTab.EnemyCards);
            _tabUnitBtn?.EnableInClassList("mce-tab-button--active", _activeTab == EditorTab.Units);
            _tabDialogueBtn?.EnableInClassList("mce-tab-button--active", _activeTab == EditorTab.Dialogues);
            _tabNarrativeFlagBtn?.EnableInClassList("mce-tab-button--active", _activeTab == EditorTab.NarrativeFlags);
            _tabDialogueRouteBtn?.EnableInClassList("mce-tab-button--active", _activeTab == EditorTab.DialogueRoutes);

            bool isDialogueTab = _activeTab == EditorTab.Dialogues;
            if (_inspectorScroll != null)
            {
                _inspectorScroll.style.display = isDialogueTab ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (_dialoguePaneHost != null)
            {
                _dialoguePaneHost.style.display = isDialogueTab ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void InitializeFilterDropdowns()
        {
            RefreshWeaponClassFilterDropdownChoices();
            if (_weaponClassFilterDropdown != null)
            {
                _weaponClassFilterDropdown.RegisterValueChangedCallback(_ =>
                {
                    int idx = _weaponClassFilterDropdown.index;
                    _filterState.WeaponClassFilter = (idx >= 0 && idx < _weaponClassFilterValues.Count)
                        ? _weaponClassFilterValues[idx]
                        : null;
                    RefreshListAndInspector(preserveSelection: true);
                });
            }

            _rarityFilterValues.Clear();
            var rarityChoices = new List<string> { "전체" };
            _rarityFilterValues.Add(null);
            foreach (ItemRarity rarity in Enum.GetValues(typeof(ItemRarity)))
            {
                _rarityFilterValues.Add(rarity);
                rarityChoices.Add(ItemRarityUtility.GetDisplayName(rarity));
            }
            if (_rarityFilterDropdown != null)
            {
                _rarityFilterDropdown.choices = rarityChoices;
                _rarityFilterDropdown.SetValueWithoutNotify(rarityChoices[0]);
                _rarityFilterDropdown.RegisterValueChangedCallback(_ =>
                {
                    int idx = _rarityFilterDropdown.index;
                    _filterState.RarityFilter = (idx >= 0 && idx < _rarityFilterValues.Count)
                        ? _rarityFilterValues[idx]
                        : null;
                    RefreshListAndInspector(preserveSelection: true);
                });
            }

            _cardTypeFilterValues.Clear();
            var cardTypeChoices = new List<string> { "전체" };
            _cardTypeFilterValues.Add(null);
            foreach (string cardType in CardListFilter.CardTypeChoices)
            {
                _cardTypeFilterValues.Add(cardType);
                cardTypeChoices.Add(cardType);
            }
            if (_cardTypeFilterDropdown != null)
            {
                _cardTypeFilterDropdown.choices = cardTypeChoices;
                _cardTypeFilterDropdown.SetValueWithoutNotify(cardTypeChoices[0]);
                _cardTypeFilterDropdown.RegisterValueChangedCallback(_ =>
                {
                    int idx = _cardTypeFilterDropdown.index;
                    _filterState.CardTypeFilter = (idx >= 0 && idx < _cardTypeFilterValues.Count)
                        ? _cardTypeFilterValues[idx]
                        : null;
                    RefreshListAndInspector(preserveSelection: true);
                });
            }
        }

        private void UpdateFilterVisibility()
        {
            DisplayStyle display = _activeTab == EditorTab.PlayerCards ? DisplayStyle.Flex : DisplayStyle.None;
            if (_showTestOnlyToggle != null)
            {
                _showTestOnlyToggle.style.display = display;
            }
            if (_playerCardFiltersContainer != null)
            {
                _playerCardFiltersContainer.style.display = display;
            }
        }

        private void UpdateResetFilterButtonState()
        {
            if (_resetFiltersBtn == null) return;
            bool includePlayerFilters = _activeTab == EditorTab.PlayerCards;
            _resetFiltersBtn.SetEnabled(_filterState.HasAnyFilter(includePlayerFilters));
        }

        private void RefreshWeaponClassFilterDropdownChoices()
        {
            _weaponClassFilterValues.Clear();
            var weaponChoices = new List<string> { "전체" };
            _weaponClassFilterValues.Add(null);

            List<string> availableClasses = _repo != null
                ? _repo.GetMergedWeaponClassesUpToMod(_repo.ActiveModId)
                : new List<string>(WeaponClassRegistry.GetAllNames());
            for (int i = 0; i < availableClasses.Count; i++)
            {
                string wc = availableClasses[i];
                _weaponClassFilterValues.Add(wc);
                string displayName = _repo != null
                    ? _repo.GetWeaponClassDisplayName(wc)
                    : WeaponClassRegistry.GetDisplayName(wc);
                weaponChoices.Add(displayName);
            }

            if (_weaponClassFilterDropdown != null)
            {
                _weaponClassFilterDropdown.choices = weaponChoices;
                int selectedIdx = 0;
                if (!string.IsNullOrWhiteSpace(_filterState.WeaponClassFilter))
                {
                    int found = _weaponClassFilterValues.FindIndex(v =>
                        !string.IsNullOrEmpty(v) && WeaponClassRegistry.AreEqual(v, _filterState.WeaponClassFilter));
                    if (found >= 0) selectedIdx = found;
                    else _filterState.WeaponClassFilter = null;
                }
                _weaponClassFilterDropdown.SetValueWithoutNotify(weaponChoices[selectedIdx]);
            }
        }

        private void ResetFilters()
        {
            _filterState.Reset();
            if (_searchField != null) _searchField.SetValueWithoutNotify(string.Empty);
            if (_showTestOnlyToggle != null) _showTestOnlyToggle.SetValueWithoutNotify(false);
            if (_dirtyOnlyToggle != null) _dirtyOnlyToggle.SetValueWithoutNotify(false);
            if (_weaponClassFilterDropdown != null && _weaponClassFilterDropdown.choices.Count > 0)
            {
                _weaponClassFilterDropdown.SetValueWithoutNotify(_weaponClassFilterDropdown.choices[0]);
            }
            if (_rarityFilterDropdown != null && _rarityFilterDropdown.choices.Count > 0)
            {
                _rarityFilterDropdown.SetValueWithoutNotify(_rarityFilterDropdown.choices[0]);
            }
            if (_cardTypeFilterDropdown != null && _cardTypeFilterDropdown.choices.Count > 0)
            {
                _cardTypeFilterDropdown.SetValueWithoutNotify(_cardTypeFilterDropdown.choices[0]);
            }
            RefreshListAndInspector(preserveSelection: true);
        }

        private CardEditorTabKind GetActiveCardTabKind()
        {
            return _activeTab == EditorTab.EnemyCards
                ? CardEditorTabKind.EnemyCard
                : CardEditorTabKind.PlayerCard;
        }

        private void RefreshListAndInspector(bool preserveSelection)
        {
            string prevId = _activeTab == EditorTab.Units
                ? _selectedUnit?.Id
                : _activeTab == EditorTab.Dialogues
                    ? _selectedDialogue?.Id
                    : _activeTab == EditorTab.NarrativeFlags
                        ? _selectedFlag?.Id
                        : _activeTab == EditorTab.DialogueRoutes
                            ? _selectedRoute?.Id
                            : _selectedCard?.Id;

            _filteredItems.Clear();
            bool includeInherited = _showInheritedToggle == null || _showInheritedToggle.value;

            if (_activeTab == EditorTab.Units)
            {
                foreach (ModRecord<NPCUnitData> rec in _repo.GetUnitsForActiveMod(includeInherited))
                {
                    if (!CardListFilter.MatchesUnit(rec, _filterState)) continue;
                    _filteredItems.Add(rec);
                }
            }
            else if (_activeTab == EditorTab.Dialogues)
            {
                foreach (ModRecord<DialogueData> rec in _repo.GetDialoguesForActiveMod(includeInherited))
                {
                    if (!CardListFilter.MatchesDialogue(rec, _filterState)) continue;
                    _filteredItems.Add(rec);
                }
            }
            else if (_activeTab == EditorTab.NarrativeFlags)
            {
                foreach (ModRecord<NarrativeFlagData> rec in _repo.GetNarrativeFlagsForActiveMod(includeInherited))
                {
                    if (!CardListFilter.MatchesNarrativeFlag(rec, _filterState)) continue;
                    _filteredItems.Add(rec);
                }
            }
            else if (_activeTab == EditorTab.DialogueRoutes)
            {
                foreach (ModRecord<DialogueRouteData> rec in _repo.GetDialogueRoutesForActiveMod(includeInherited))
                {
                    if (!CardListFilter.MatchesDialogueRoute(rec, _filterState)) continue;
                    _filteredItems.Add(rec);
                }
            }
            else
            {
                CardEditorTabKind targetKind = GetActiveCardTabKind();
                foreach (ModRecord<CardData> rec in _repo.GetCardsForActiveMod(includeInherited))
                {
                    if (!CardListFilter.MatchesCard(rec, targetKind, _repo.EnemyReferencedCardIds, _filterState)) continue;
                    _filteredItems.Add(rec);
                }
            }

            UpdateResetFilterButtonState();

            if (_listCountLabel != null)
            {
                _listCountLabel.text = $"{_filteredItems.Count}개";
            }

            if (_listView != null)
            {
                _listView.itemsSource = _filteredItems;
                _listView.Rebuild();

                int targetIndex = -1;
                if (preserveSelection && !string.IsNullOrEmpty(prevId))
                {
                    targetIndex = _filteredItems.FindIndex(item => GetItemId(item) == prevId);
                }

                if (targetIndex < 0 && _filteredItems.Count > 0)
                {
                    targetIndex = 0;
                }

                if (targetIndex >= 0)
                {
                    _listView.SetSelection(targetIndex);
                    BindInspectorItem(_filteredItems[targetIndex]);
                }
                else
                {
                    _listView.ClearSelection();
                    BindInspectorItem(null);
                }
            }
        }

        private VisualElement MakeListItem()
        {
            var row = new VisualElement();
            row.AddToClassList("mce-list-item");

            var nameLabel = new Label { name = "name" };
            nameLabel.AddToClassList("mce-list-item-name");

            var dirtyBadge = new Label("*") { name = "dirty" };
            dirtyBadge.AddToClassList("mce-badge");
            dirtyBadge.AddToClassList("mce-badge-dirty");

            var sourceBadge = new Label { name = "source" };
            sourceBadge.AddToClassList("mce-badge");

            row.Add(nameLabel);
            row.Add(dirtyBadge);
            row.Add(sourceBadge);
            return row;
        }

        private void BindListItem(VisualElement element, int index)
        {
            if (index < 0 || index >= _filteredItems.Count) return;

            object item = _filteredItems[index];
            var nameLabel = element.Q<Label>("name");
            var dirtyBadge = element.Q<Label>("dirty");
            var sourceBadge = element.Q<Label>("source");

            sourceBadge.RemoveFromClassList("mce-badge-core");
            sourceBadge.RemoveFromClassList("mce-badge-override");
            sourceBadge.RemoveFromClassList("mce-badge-modonly");
            sourceBadge.RemoveFromClassList("mce-badge-shadowed");

            if (item is ModRecord<CardData> cardRec)
            {
                nameLabel.text = cardRec.Id;
                dirtyBadge.style.display = cardRec.IsDirty ? DisplayStyle.Flex : DisplayStyle.None;
                sourceBadge.text = GetShortBadge(cardRec.OverrideMetadata.State);
                sourceBadge.AddToClassList(GetBadgeClass(cardRec.OverrideMetadata.State));
            }
            else if (item is ModRecord<NPCUnitData> unitRec)
            {
                nameLabel.text = unitRec.Id;
                dirtyBadge.style.display = unitRec.IsDirty ? DisplayStyle.Flex : DisplayStyle.None;
                sourceBadge.text = GetShortBadge(unitRec.OverrideMetadata.State);
                sourceBadge.AddToClassList(GetBadgeClass(unitRec.OverrideMetadata.State));
            }
            else if (item is ModRecord<DialogueData> dlgRec)
            {
                nameLabel.text = dlgRec.Id;
                dirtyBadge.style.display = dlgRec.IsDirty ? DisplayStyle.Flex : DisplayStyle.None;
                sourceBadge.text = GetShortBadge(dlgRec.OverrideMetadata.State);
                sourceBadge.AddToClassList(GetBadgeClass(dlgRec.OverrideMetadata.State));
            }
            else if (item is ModRecord<NarrativeFlagData> flagRec)
            {
                nameLabel.text = flagRec.Id;
                dirtyBadge.style.display = flagRec.IsDirty ? DisplayStyle.Flex : DisplayStyle.None;
                sourceBadge.text = GetShortBadge(flagRec.OverrideMetadata.State);
                sourceBadge.AddToClassList(GetBadgeClass(flagRec.OverrideMetadata.State));
            }
            else if (item is ModRecord<DialogueRouteData> routeRec)
            {
                nameLabel.text = routeRec.Data != null ? $"[P:{routeRec.Data.priority}] {routeRec.Id}" : routeRec.Id;
                dirtyBadge.style.display = routeRec.IsDirty ? DisplayStyle.Flex : DisplayStyle.None;
                sourceBadge.text = GetShortBadge(routeRec.OverrideMetadata.State);
                sourceBadge.AddToClassList(GetBadgeClass(routeRec.OverrideMetadata.State));
            }
        }

        private void HandleListSelectionChanged(IEnumerable<object> selected)
        {
            object first = selected?.FirstOrDefault();
            BindInspectorItem(first);
        }

        private void BindInspectorItem(object item)
        {
            _selectedCard = item as ModRecord<CardData>;
            _selectedUnit = item as ModRecord<NPCUnitData>;
            _selectedDialogue = item as ModRecord<DialogueData>;
            _selectedFlag = item as ModRecord<NarrativeFlagData>;
            _selectedRoute = item as ModRecord<DialogueRouteData>;

            if (_activeTab == EditorTab.Dialogues)
            {
                _dialoguePane?.Bind(_selectedDialogue, resetSessionPositions: true);
                RunValidationOnSelected();
                UpdateUnsavedState();
                return;
            }

            if (_inspectorContainer == null) return;
            _inspectorContainer.Clear();

            if (_selectedCard != null)
            {
                _cardPane.Bind(_selectedCard, GetActiveCardTabKind());
                _inspectorContainer.Add(_cardPane.Root);
                RunValidationOnSelected();
            }
            else if (_selectedUnit != null)
            {
                _unitPane.Bind(_selectedUnit);
                _inspectorContainer.Add(_unitPane.Root);
                RunValidationOnSelected();
            }
            else if (_selectedFlag != null)
            {
                _flagPane.Bind(_selectedFlag);
                _inspectorContainer.Add(_flagPane.Root);
                RunValidationOnSelected();
            }
            else if (_selectedRoute != null)
            {
                _routePane.Bind(_selectedRoute);
                _inspectorContainer.Add(_routePane.Root);
                RunValidationOnSelected();
            }
            else
            {
                var empty = new Label("표시할 항목이 없습니다.");
                empty.AddToClassList("mce-empty-state");
                _inspectorContainer.Add(empty);
                _validationBar?.SetIssues(Array.Empty<ValidationIssue>());
            }

            UpdateUnsavedState();
        }

        private void HandleActiveRecordModified()
        {
            if (_selectedCard != null) _selectedCard.RefreshDirtyState(_repo.DocumentStore);
            if (_selectedUnit != null) _selectedUnit.RefreshDirtyState(_repo.DocumentStore);
            if (_selectedDialogue != null) _selectedDialogue.RefreshDirtyState(_repo.DocumentStore);
            if (_selectedFlag != null) _selectedFlag.RefreshDirtyState(_repo.DocumentStore);
            if (_selectedRoute != null) _selectedRoute.RefreshDirtyState(_repo.DocumentStore);

            _listView?.RefreshItems();
            RunValidationOnSelected();
            UpdateUnsavedState();
        }

        private void HandleLuaBufferChanged()
        {
            RunValidationOnSelected();
            UpdateUnsavedState();
        }

        private string ResolveLiveLuaBuffer(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_repo != null && _repo.LuaDrafts.TryGetDraft(path, out string draftText)) return draftText;
            if (_cardPane != null && _cardPane.TryGetUnsavedLuaBuffer(path, out string cardText)) return cardText;
            if (_unitPane != null && _unitPane.TryGetUnsavedLuaBuffer(path, out string unitText)) return unitText;
            if (_dialoguePane != null && _dialoguePane.TryGetUnsavedLuaBuffer(path, out string dlgText)) return dlgText;
            if (_routePane != null && _routePane.TryGetUnsavedLuaBuffer(path, out string routeText)) return routeText;
            return null;
        }

        private bool HasAnyUnsavedLuaChanges()
        {
            return (_repo != null && _repo.LuaDrafts.HasAnyDrafts) ||
                   (_cardPane != null && _cardPane.HasUnsavedLuaChanges) ||
                   (_unitPane != null && _unitPane.HasUnsavedLuaChanges) ||
                   (_dialoguePane != null && _dialoguePane.HasUnsavedLuaChanges) ||
                   (_routePane != null && _routePane.HasUnsavedLuaChanges);
        }

        private void RunValidationOnSelected()
        {
            if (_validationBar == null) return;

            if (_selectedCard != null)
            {
                _validationBar.SetIssues(_validator.ValidateCard(_selectedCard, ResolveLiveLuaBuffer));
            }
            else if (_selectedUnit != null)
            {
                _validationBar.SetIssues(_validator.ValidateUnit(_selectedUnit, ResolveLiveLuaBuffer));
            }
            else if (_selectedDialogue != null)
            {
                _validationBar.SetIssues(_validator.ValidateDialogue(_selectedDialogue, ResolveLiveLuaBuffer));
            }
            else if (_selectedFlag != null)
            {
                _validationBar.SetIssues(_validator.ValidateNarrativeFlag(_selectedFlag));
            }
            else if (_selectedRoute != null)
            {
                _validationBar.SetIssues(_validator.ValidateDialogueRoute(_selectedRoute, ResolveLiveLuaBuffer));
            }
            else
            {
                _validationBar.SetIssues(Array.Empty<ValidationIssue>());
            }
        }

        private void HandleValidationFieldFocus(string fieldKey)
        {
            if (_selectedCard != null) _cardPane.FocusField(fieldKey);
            else if (_selectedUnit != null) _unitPane.FocusField(fieldKey);
            else if (_selectedDialogue != null) _dialoguePane?.FocusField(fieldKey);
            else if (_selectedFlag != null) _flagPane?.FocusField(fieldKey);
            else if (_selectedRoute != null) _routePane?.FocusField(fieldKey);
        }

        private bool TrySaveModifiedRecords()
        {
            var dirtyCards = _repo.Layers
                .SelectMany(l => _repo.GetAllCardRecordsInMod(l.ModId))
                .Where(r => r.IsDirty)
                .ToList();
            var dirtyUnits = _repo.Layers
                .SelectMany(l => _repo.GetAllUnitRecordsInMod(l.ModId))
                .Where(r => r.IsDirty)
                .ToList();
            var dirtyDialogues = _repo.Layers
                .SelectMany(l => _repo.GetAllDialogueRecordsInMod(l.ModId))
                .Where(r => r.IsDirty)
                .ToList();
            var dirtyFlags = _repo.Layers
                .SelectMany(l => _repo.GetAllNarrativeFlagRecordsInMod(l.ModId))
                .Where(r => r.IsDirty)
                .ToList();
            var dirtyRoutes = _repo.Layers
                .SelectMany(l => _repo.GetAllDialogueRouteRecordsInMod(l.ModId))
                .Where(r => r.IsDirty)
                .ToList();

            bool hasDirtyLua = HasAnyUnsavedLuaChanges();
            if (dirtyCards.Count == 0 && dirtyUnits.Count == 0 && dirtyDialogues.Count == 0 &&
                dirtyFlags.Count == 0 && dirtyRoutes.Count == 0 && !hasDirtyLua)
            {
                ShowNotification(new GUIContent("저장할 변경사항이 없습니다."));
                return true;
            }

            // 저장 전 검증: Error가 1건이라도 있으면 저장 차단 (인라인 Lua 미저장 버퍼 포함)
            var blockingErrors = new List<string>();
            foreach (var rec in dirtyCards)
            {
                var issues = _validator.ValidateCard(rec, ResolveLiveLuaBuffer);
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    blockingErrors.Add($"[Card:{rec.Id}] {issue.Message}");
                }
            }
            foreach (var rec in dirtyUnits)
            {
                var issues = _validator.ValidateUnit(rec, ResolveLiveLuaBuffer);
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    blockingErrors.Add($"[Unit:{rec.Id}] {issue.Message}");
                }
            }
            foreach (var rec in dirtyDialogues)
            {
                var issues = _validator.ValidateDialogue(rec, ResolveLiveLuaBuffer);
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    blockingErrors.Add($"[Dialogue:{rec.Id}] {issue.Message}");
                }
            }
            foreach (var rec in dirtyFlags)
            {
                var issues = _validator.ValidateNarrativeFlag(rec);
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    blockingErrors.Add($"[NarrativeFlag:{rec.Id}] {issue.Message}");
                }
            }
            foreach (var rec in dirtyRoutes)
            {
                var issues = _validator.ValidateDialogueRoute(rec, ResolveLiveLuaBuffer);
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    blockingErrors.Add($"[DialogueRoute:{rec.Id}] {issue.Message}");
                }
            }

            // 모든 미저장 인라인 Lua 드래프트(비활성 탭 포함)를 파일 쓰기 전 일괄 정적 린트 검증
            List<ModLuaDraftEntry> dirtyLuaDrafts = _repo.LuaDrafts.GetAllDrafts();
            if (dirtyLuaDrafts.Count > 0)
            {
                for (int i = 0; i < dirtyLuaDrafts.Count; i++)
                {
                    ModLuaDraftEntry draft = dirtyLuaDrafts[i];
                    LuaLintContext ctx = draft.LintContext as LuaLintContext ?? new LuaLintContext();
                    List<ValidationIssue> luaIssues = _validator.LuaLinter.Lint(draft.Text, ctx);
                    string fileName = Path.GetFileName(draft.FilePath);
                    for (int j = 0; j < luaIssues.Count; j++)
                    {
                        if (luaIssues[j].Severity == ValidationSeverity.Error)
                        {
                            blockingErrors.Add($"[Lua:{fileName}] {luaIssues[j].Message}");
                        }
                    }
                }
            }

            if (blockingErrors.Count > 0)
            {
                EditorUtility.DisplayDialog(
                    "저장 차단 (검증 오류)",
                    "다음 오류를 수정해야 저장할 수 있습니다:\n\n" + string.Join("\n", blockingErrors.Take(10)),
                    "확인");
                RunValidationOnSelected();
                return false;
            }

            // 외부 파일 수정 충돌도 파일 쓰기 전 일괄 확인하여 부분 저장 방지
            if (dirtyLuaDrafts.Count > 0)
            {
                var externalConflicts = new List<string>();
                for (int i = 0; i < dirtyLuaDrafts.Count; i++)
                {
                    ModLuaDraftEntry draft = dirtyLuaDrafts[i];
                    if (_fs.FileExists(draft.FilePath) &&
                        _fs.GetLastWriteTimeUtc(draft.FilePath) > draft.LoadedWriteTimeUtc.AddSeconds(1))
                    {
                        externalConflicts.Add(Path.GetFileName(draft.FilePath));
                    }
                }

                if (externalConflicts.Count > 0)
                {
                    if (!EditorUtility.DisplayDialog(
                        "외부 파일 수정 감지 (Lua)",
                        "다음 Lua 파일이 외부에서 수정되었습니다:\n\n" +
                        string.Join("\n", externalConflicts.Take(10)) +
                        "\n\n현재 인라인 편집 내용으로 덮어쓰시겠습니까?",
                        "덮어쓰기",
                        "취소"))
                    {
                        RunValidationOnSelected();
                        return false;
                    }
                }
            }

            int savedLuaCount = 0;
            if (dirtyLuaDrafts.Count > 0)
            {
                for (int i = 0; i < dirtyLuaDrafts.Count; i++)
                {
                    ModLuaDraftEntry draft = dirtyLuaDrafts[i];
                    string normalized = (draft.Text ?? string.Empty).Replace("\r\n", "\n");
                    _fs.WriteAllText(draft.FilePath, normalized);
                    _repo.LuaDrafts.RemoveDraft(draft.FilePath);
                    savedLuaCount++;
                }
                _repo.RefreshLuaScriptIndices();
            }

            bool createLuaIfMissing = _createLuaOnSaveToggle != null && _createLuaOnSaveToggle.value;
            if (createLuaIfMissing)
            {
                foreach (var rec in dirtyCards)
                {
                    string luaPath = _repo.ResolveCardLuaPath(rec.ModId, rec.Id, out bool exists);
                    if (!exists && !string.IsNullOrEmpty(luaPath))
                    {
                        _fs.WriteAllText(luaPath, ModLuaScaffoldTemplates.BuildCardLuaTemplate(rec.Data));
                    }
                }
                foreach (var rec in dirtyUnits)
                {
                    string luaPath = _repo.ResolveUnitLuaPath(rec.ModId, rec.Id, out bool exists);
                    if (!exists && !string.IsNullOrEmpty(luaPath))
                    {
                        _fs.WriteAllText(luaPath, ModLuaScaffoldTemplates.BuildUnitLuaTemplate(rec.Data));
                    }
                }
            }

            int savedCount = _repo.SaveModifiedOnly() + savedLuaCount;
            _listView?.RefreshItems();
            if (_selectedCard != null) _cardPane.Bind(_selectedCard, GetActiveCardTabKind());
            if (_selectedUnit != null) _unitPane.Bind(_selectedUnit);
            if (_selectedDialogue != null) _dialoguePane?.Bind(_selectedDialogue, resetSessionPositions: false);
            if (_selectedFlag != null) _flagPane?.Bind(_selectedFlag);
            if (_selectedRoute != null) _routePane?.Bind(_selectedRoute);
            RunValidationOnSelected();
            UpdateUnsavedState();
            ShowNotification(new GUIContent($"저장 완료: {savedCount}개 파일"));
            return true;
        }

        private void UpdateUnsavedState()
        {
            bool dirty = (_repo != null && _repo.HasAnyDirtyRecords()) || HasAnyUnsavedLuaChanges();
            hasUnsavedChanges = dirty;
            saveChangesMessage = "저장되지 않은 모드 콘텐츠 변경사항이 있습니다. 저장하고 닫으시겠습니까?";
        }

        private void OpenRenameModal()
        {
            if (_selectedCard != null && !_selectedCard.IsReadOnlyFromLowerLayer)
            {
                RenameIdModalWindow.OpenForCard(_repo, _selectedCard, result =>
                {
                    RefreshListAndInspector(preserveSelection: true);
                    UpdateUnsavedState();
                    ShowNotification(new GUIContent($"ID 변경 완료: {_selectedCard?.Id}"));
                });
            }
            else if (_selectedUnit != null && !_selectedUnit.IsReadOnlyFromLowerLayer)
            {
                RenameIdModalWindow.OpenForUnit(_repo, _selectedUnit, result =>
                {
                    RefreshListAndInspector(preserveSelection: true);
                    UpdateUnsavedState();
                    ShowNotification(new GUIContent($"ID 변경 완료: {_selectedUnit?.Id}"));
                });
            }
        }

        private void CreateOverrideForSelected()
        {
            if (_selectedCard != null && _selectedCard.IsReadOnlyFromLowerLayer)
            {
                ModRecord<CardData> created = _repo.CreateCardOverrideInActiveMod(_selectedCard);
                _selectedCard = created;
                RefreshListAndInspector(preserveSelection: true);
                ShowNotification(new GUIContent($"오버라이드 생성 완료: {created.Id}"));
            }
            else if (_selectedUnit != null && _selectedUnit.IsReadOnlyFromLowerLayer)
            {
                ModRecord<NPCUnitData> created = _repo.CreateUnitOverrideInActiveMod(_selectedUnit);
                _selectedUnit = created;
                RefreshListAndInspector(preserveSelection: true);
                ShowNotification(new GUIContent($"오버라이드 생성 완료: {created.Id}"));
            }
            else if (_selectedDialogue != null && _selectedDialogue.IsReadOnlyFromLowerLayer)
            {
                ModRecord<DialogueData> created = _repo.CreateDialogueOverrideInActiveMod(_selectedDialogue);
                _selectedDialogue = created;
                RefreshListAndInspector(preserveSelection: true);
                ShowNotification(new GUIContent($"오버라이드 생성 완료: {created.Id}"));
            }
            else if (_selectedFlag != null && _selectedFlag.IsReadOnlyFromLowerLayer)
            {
                ModRecord<NarrativeFlagData> created = _repo.CreateNarrativeFlagOverrideInActiveMod(_selectedFlag);
                _selectedFlag = created;
                RefreshListAndInspector(preserveSelection: true);
                ShowNotification(new GUIContent($"오버라이드 생성 완료: {created.Id}"));
            }
            else if (_selectedRoute != null && _selectedRoute.IsReadOnlyFromLowerLayer)
            {
                ModRecord<DialogueRouteData> created = _repo.CreateDialogueRouteOverrideInActiveMod(_selectedRoute);
                _selectedRoute = created;
                RefreshListAndInspector(preserveSelection: true);
                ShowNotification(new GUIContent($"오버라이드 생성 완료: {created.Id}"));
            }
        }

        private void RevertOverrideForSelected()
        {
            if (!EditorUtility.DisplayDialog("오버라이드 원복", "현재 모드의 오버라이드 YAML을 삭제하고 하위 레이어 값으로 복구하시겠습니까?", "원복", "취소"))
            {
                return;
            }

            if (_selectedCard != null)
            {
                _repo.RevertCardOverride(_selectedCard);
            }
            else if (_selectedUnit != null)
            {
                _repo.RevertUnitOverride(_selectedUnit);
            }
            else if (_selectedDialogue != null)
            {
                _repo.RevertDialogueOverride(_selectedDialogue);
            }
            else if (_selectedFlag != null)
            {
                _repo.RevertNarrativeFlagOverride(_selectedFlag);
            }
            else if (_selectedRoute != null)
            {
                _repo.RevertDialogueRouteOverride(_selectedRoute);
            }
            RefreshListAndInspector(preserveSelection: true);
            UpdateUnsavedState();
        }

        private void CreateOrOpenLuaForSelectedCard()
        {
            if (_selectedCard == null) return;
            string luaPath = _repo.ResolveCardLuaPath(_selectedCard.ModId, _selectedCard.Id, out bool exists);
            if (!exists)
            {
                _fs.WriteAllText(luaPath, ModLuaScaffoldTemplates.BuildCardLuaTemplate(_selectedCard.Data));
                _repo.RefreshLuaScriptIndices();
                _cardPane.Bind(_selectedCard, GetActiveCardTabKind());
                RunValidationOnSelected();
                ShowNotification(new GUIContent("카드 최소 Lua 템플릿 생성 완료"));
            }
            InternalEditorUtility.OpenFileAtLineExternal(luaPath, 1);
        }

        private void CreateOrOpenLuaForSelectedUnit()
        {
            if (_selectedUnit == null) return;
            string luaPath = _repo.ResolveUnitLuaPath(_selectedUnit.ModId, _selectedUnit.Id, out bool exists);
            if (!exists)
            {
                _fs.WriteAllText(luaPath, ModLuaScaffoldTemplates.BuildUnitLuaTemplate(_selectedUnit.Data));
                _repo.RefreshLuaScriptIndices();
                _unitPane.Bind(_selectedUnit);
                RunValidationOnSelected();
                ShowNotification(new GUIContent("유닛 AI 최소 Lua 템플릿 생성 완료"));
            }
            InternalEditorUtility.OpenFileAtLineExternal(luaPath, 1);
        }

        private void JumpToCardById(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return;

            var cardRec = _repo.GetCardsForActiveMod(includeInheritedLowerLayers: true).Find(r => r.Id == cardId);
            if (cardRec == null) return;

            CardEditorTabKind kind = CardTabClassifier.Classify(cardRec.Data, _repo.EnemyReferencedCardIds);
            _activeTab = kind == CardEditorTabKind.EnemyCard ? EditorTab.EnemyCards : EditorTab.PlayerCards;
            UpdateTabVisuals();
            UpdateFilterVisibility();
            _selectedCard = cardRec;
            RefreshListAndInspector(preserveSelection: true);
        }

        private void JumpToDialogueAndPreview(string dialogueId, string entryNodeId)
        {
            JumpToDialogueAndPreview(dialogueId, entryNodeId, openPreview: true);
        }

        private void JumpToDialogueAndPreview(string dialogueId, string entryNodeId, bool openPreview)
        {
            if (string.IsNullOrEmpty(dialogueId)) return;

            var dlgRec = _repo.GetDialoguesForActiveMod(includeInheritedLowerLayers: true).Find(r => r.Id == dialogueId);
            if (dlgRec == null)
            {
                ShowNotification(new GUIContent($"대화를 찾을 수 없습니다: {dialogueId}"));
                return;
            }

            _activeTab = EditorTab.Dialogues;
            UpdateTabVisuals();
            UpdateFilterVisibility();
            _selectedDialogue = dlgRec;
            RefreshListAndInspector(preserveSelection: true);
            if (openPreview)
            {
                _dialoguePane?.OpenPreviewAtNode(entryNodeId);
            }
        }

        private void CreateNewUserModPrompt()
        {
            PromptTextWindow.Open("새 유저 모드 생성", "모드 폴더명 (영문/숫자 권장):", "MyNewMod", modName =>
            {
                try
                {
                    _repo.CreateUserMod(modName);
                    RefreshModSelector();
                    RefreshListAndInspector(preserveSelection: false);
                }
                catch (Exception ex)
                {
                    EditorUtility.DisplayDialog("모드 생성 실패", ex.Message, "확인");
                }
            });
        }

        private void CreateNewItemPrompt()
        {
            string defaultId = _activeTab == EditorTab.EnemyCards
                ? "적_신규카드"
                : _activeTab == EditorTab.Units
                    ? "NewEnemyUnit"
                    : _activeTab == EditorTab.Dialogues
                        ? "Area_Npc_Dialogue"
                        : _activeTab == EditorTab.NarrativeFlags
                            ? "story_new_flag"
                            : _activeTab == EditorTab.DialogueRoutes
                                ? "Route_Hideout_Ascetic_New"
                                : "신규카드";

            string fieldLabel = _activeTab == EditorTab.Dialogues
                ? "고유 dialogueID (권장: <Area>_<Npc>_Dialogue):"
                : _activeTab == EditorTab.NarrativeFlags
                    ? "고유 flagId (예: killed_boss_1, talk_count):"
                    : _activeTab == EditorTab.DialogueRoutes
                        ? "고유 routeId (예: Route_Hideout_Ascetic_Intro):"
                        : "고유 ID:";

            PromptTextWindow.Open("신규 항목 생성", fieldLabel, defaultId, newId =>
            {
                if (!ModContentValidator.IsValidIdSyntax(newId, out string err))
                {
                    EditorUtility.DisplayDialog("유효하지 않은 ID", err, "확인");
                    return;
                }

                if (_activeTab == EditorTab.Dialogues)
                {
                    if (_repo.HasDuplicateDialogueIdInMod(_repo.ActiveModId, newId))
                    {
                        EditorUtility.DisplayDialog("중복 ID", $"동일 모드에 이미 존재하는 dialogueID입니다: '{newId}'", "확인");
                        return;
                    }
                    _selectedDialogue = _repo.AddNewDialogue(CardTabClassifier.CreateNewDialogue(newId));
                }
                else if (_activeTab == EditorTab.NarrativeFlags)
                {
                    if (_repo.HasDuplicateNarrativeFlagIdInMod(_repo.ActiveModId, newId))
                    {
                        EditorUtility.DisplayDialog("중복 ID", $"동일 모드에 이미 존재하는 flagId입니다: '{newId}'", "확인");
                        return;
                    }
                    _selectedFlag = _repo.AddNewNarrativeFlag(new NarrativeFlagData
                    {
                        flagId = newId,
                        displayName = newId,
                        category = "Story",
                        valueType = NarrativeFlagValueType.Bool
                    });
                }
                else if (_activeTab == EditorTab.DialogueRoutes)
                {
                    if (_repo.HasDuplicateDialogueRouteIdInMod(_repo.ActiveModId, newId))
                    {
                        EditorUtility.DisplayDialog("중복 ID", $"동일 모드에 이미 존재하는 routeId입니다: '{newId}'", "확인");
                        return;
                    }
                    var knownTargets = _repo.CollectKnownRouteTargetKeys(_repo.ActiveModId);
                    var mergedDlgs = _repo.GetMergedDialoguesUpToMod(_repo.ActiveModId);
                    _selectedRoute = _repo.AddNewDialogueRoute(new DialogueRouteData
                    {
                        routeId = newId,
                        targetKey = knownTargets.Count > 0 ? knownTargets[0] : "Hideout_Ascetic",
                        dialogueID = mergedDlgs.Keys.OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault() ?? string.Empty,
                        priority = 10,
                        markDialogueSeenOnStart = true
                    });
                }
                else
                {
                    bool isCard = _activeTab != EditorTab.Units;
                    if (_repo.HasDuplicateIdInMod(_repo.ActiveModId, isCard, newId))
                    {
                        EditorUtility.DisplayDialog("중복 ID", $"동일 모드에 이미 존재하는 ID입니다: '{newId}'", "확인");
                        return;
                    }

                    if (_activeTab == EditorTab.PlayerCards)
                    {
                        _selectedCard = _repo.AddNewCard(CardTabClassifier.CreateNewPlayerCard(newId));
                    }
                    else if (_activeTab == EditorTab.EnemyCards)
                    {
                        _selectedCard = _repo.AddNewCard(CardTabClassifier.CreateNewEnemyCard(newId));
                    }
                    else
                    {
                        _selectedUnit = _repo.AddNewUnit(CardTabClassifier.CreateNewUnit(newId));
                    }
                }

                RefreshListAndInspector(preserveSelection: true);
                UpdateUnsavedState();
            });
        }

        private void DuplicateSelectedItemPrompt()
        {
            if (_selectedCard != null)
            {
                PromptTextWindow.Open("카드 복제", "새 카드 ID:", _selectedCard.Id + "_Copy", newId =>
                {
                    if (!ModContentValidator.IsValidIdSyntax(newId, out string err) ||
                        _repo.HasDuplicateIdInMod(_repo.ActiveModId, isCard: true, newId))
                    {
                        EditorUtility.DisplayDialog("복제 실패", err ?? $"중복 ID: '{newId}'", "확인");
                        return;
                    }
                    _selectedCard = _repo.DuplicateCardInActiveMod(_selectedCard, newId);
                    RefreshListAndInspector(preserveSelection: true);
                    UpdateUnsavedState();
                });
            }
            else if (_selectedUnit != null)
            {
                PromptTextWindow.Open("유닛 복제", "새 유닛 ID:", _selectedUnit.Id + "_Copy", newId =>
                {
                    if (!ModContentValidator.IsValidIdSyntax(newId, out string err) ||
                        _repo.HasDuplicateIdInMod(_repo.ActiveModId, isCard: false, newId))
                    {
                        EditorUtility.DisplayDialog("복제 실패", err ?? $"중복 ID: '{newId}'", "확인");
                        return;
                    }
                    _selectedUnit = _repo.DuplicateUnitInActiveMod(_selectedUnit, newId);
                    RefreshListAndInspector(preserveSelection: true);
                    UpdateUnsavedState();
                });
            }
            else if (_selectedDialogue != null)
            {
                PromptTextWindow.Open("다이얼로그 복제", "새 dialogueID (권장: <Area>_<Npc>_Dialogue):", _selectedDialogue.Id + "_Copy", newId =>
                {
                    if (!ModContentValidator.IsValidIdSyntax(newId, out string err) ||
                        _repo.HasDuplicateDialogueIdInMod(_repo.ActiveModId, newId))
                    {
                        EditorUtility.DisplayDialog("복제 실패", err ?? $"중복 dialogueID: '{newId}'", "확인");
                        return;
                    }
                    _selectedDialogue = _repo.DuplicateDialogueInActiveMod(_selectedDialogue, newId);
                    RefreshListAndInspector(preserveSelection: true);
                    UpdateUnsavedState();
                });
            }
            else if (_selectedFlag != null)
            {
                PromptTextWindow.Open("서사 플래그 복제", "새 flagId:", _selectedFlag.Id + "_copy", newId =>
                {
                    if (!ModContentValidator.IsValidIdSyntax(newId, out string err) ||
                        _repo.HasDuplicateNarrativeFlagIdInMod(_repo.ActiveModId, newId))
                    {
                        EditorUtility.DisplayDialog("복제 실패", err ?? $"중복 flagId: '{newId}'", "확인");
                        return;
                    }
                    _selectedFlag = _repo.DuplicateNarrativeFlagInActiveMod(_selectedFlag, newId);
                    RefreshListAndInspector(preserveSelection: true);
                    UpdateUnsavedState();
                });
            }
            else if (_selectedRoute != null)
            {
                PromptTextWindow.Open("대화 라우트 복제", "새 routeId:", _selectedRoute.Id + "_Copy", newId =>
                {
                    if (!ModContentValidator.IsValidIdSyntax(newId, out string err) ||
                        _repo.HasDuplicateDialogueRouteIdInMod(_repo.ActiveModId, newId))
                    {
                        EditorUtility.DisplayDialog("복제 실패", err ?? $"중복 routeId: '{newId}'", "확인");
                        return;
                    }
                    _selectedRoute = _repo.DuplicateDialogueRouteInActiveMod(_selectedRoute, newId);
                    RefreshListAndInspector(preserveSelection: true);
                    UpdateUnsavedState();
                });
            }
        }

        private void DeleteSelectedItemPrompt()
        {
            if (_selectedCard == null && _selectedUnit == null && _selectedDialogue == null &&
                _selectedFlag == null && _selectedRoute == null) return;
            if ((_selectedCard != null && _selectedCard.IsReadOnlyFromLowerLayer) ||
                (_selectedUnit != null && _selectedUnit.IsReadOnlyFromLowerLayer) ||
                (_selectedDialogue != null && _selectedDialogue.IsReadOnlyFromLowerLayer) ||
                (_selectedFlag != null && _selectedFlag.IsReadOnlyFromLowerLayer) ||
                (_selectedRoute != null && _selectedRoute.IsReadOnlyFromLowerLayer))
            {
                EditorUtility.DisplayDialog("삭제 불가", "하위 레이어(읽기 전용) 항목은 삭제할 수 없습니다.", "확인");
                return;
            }

            if (_selectedDialogue != null)
            {
                if (!EditorUtility.DisplayDialog("다이얼로그 삭제 확인", $"다이얼로그 '{_selectedDialogue.Id}'을(를) 삭제하시겠습니까?", "삭제", "취소"))
                {
                    return;
                }

                _repo.DeleteDialogue(_selectedDialogue);
                _selectedDialogue = null;
                RefreshListAndInspector(preserveSelection: false);
                UpdateUnsavedState();
                return;
            }

            if (_selectedFlag != null)
            {
                if (!EditorUtility.DisplayDialog("서사 플래그 삭제 확인", $"플래그 '{_selectedFlag.Id}'을(를) 삭제하시겠습니까?", "삭제", "취소"))
                {
                    return;
                }

                _repo.DeleteNarrativeFlag(_selectedFlag);
                _selectedFlag = null;
                RefreshListAndInspector(preserveSelection: false);
                UpdateUnsavedState();
                return;
            }

            if (_selectedRoute != null)
            {
                if (!EditorUtility.DisplayDialog("대화 라우트 삭제 확인", $"라우트 '{_selectedRoute.Id}'을(를) 삭제하시겠습니까?", "삭제", "취소"))
                {
                    return;
                }

                _repo.DeleteDialogueRoute(_selectedRoute);
                _selectedRoute = null;
                RefreshListAndInspector(preserveSelection: false);
                UpdateUnsavedState();
                return;
            }

            var scanner = new ModReferenceScanner(_repo);
            if (_selectedCard != null)
            {
                var hits = scanner.ScanCardReferences(_selectedCard.Id);
                string msg = hits.Count > 0
                    ? $"'{_selectedCard.Id}'을(를) 참조하는 파일이 {hits.Count}건 있습니다.\n정말 삭제하시겠습니까?"
                    : $"카드 '{_selectedCard.Id}'을(를) 삭제하시겠습니까?";
                if (!EditorUtility.DisplayDialog("카드 삭제 확인", msg, "삭제", "취소")) return;

                _repo.DeleteCard(_selectedCard, deleteCompanionLua: false, deleteCompanionIcon: false);
                _selectedCard = null;
            }
            else if (_selectedUnit != null)
            {
                var hits = scanner.ScanUnitReferences(_selectedUnit.Id);
                string msg = hits.Count > 0
                    ? $"'{_selectedUnit.Id}'을(를) 참조하는 파일이 {hits.Count}건 있습니다.\n정말 삭제하시겠습니까?"
                    : $"유닛 '{_selectedUnit.Id}'을(를) 삭제하시겠습니까?";
                if (!EditorUtility.DisplayDialog("유닛 삭제 확인", msg, "삭제", "취소")) return;

                _repo.DeleteUnit(_selectedUnit, deleteCompanionLua: false);
                _selectedUnit = null;
            }

            RefreshListAndInspector(preserveSelection: false);
            UpdateUnsavedState();
        }

        private static string GetItemId(object item)
        {
            if (item is ModRecord<CardData> c) return c.Id;
            if (item is ModRecord<NPCUnitData> u) return u.Id;
            if (item is ModRecord<DialogueData> d) return d.Id;
            if (item is ModRecord<NarrativeFlagData> f) return f.Id;
            if (item is ModRecord<DialogueRouteData> r) return r.Id;
            return string.Empty;
        }

        private static string GetShortBadge(ModOverrideState state)
        {
            switch (state)
            {
                case ModOverrideState.Override: return "OVR";
                case ModOverrideState.ModOnly: return "MOD";
                case ModOverrideState.Shadowed: return "SHD";
                default: return "CORE";
            }
        }

        private static string GetBadgeClass(ModOverrideState state)
        {
            switch (state)
            {
                case ModOverrideState.Override: return "mce-badge-override";
                case ModOverrideState.ModOnly: return "mce-badge-modonly";
                case ModOverrideState.Shadowed: return "mce-badge-shadowed";
                default: return "mce-badge-core";
            }
        }

        private sealed class PromptTextWindow : EditorWindow
        {
            private string _label;
            private string _value;
            private Action<string> _onConfirm;

            public static void Open(string title, string label, string defaultValue, Action<string> onConfirm)
            {
                var win = CreateInstance<PromptTextWindow>();
                win.titleContent = new GUIContent(title);
                win.minSize = new Vector2(360, 110);
                win.maxSize = new Vector2(460, 120);
                win._label = label;
                win._value = defaultValue;
                win._onConfirm = onConfirm;
                win.ShowUtility();
            }

            private void CreateGUI()
            {
                VisualElement root = rootVisualElement;
                root.style.paddingLeft = 10;
                root.style.paddingRight = 10;
                root.style.paddingTop = 10;

                var field = new TextField(_label) { value = _value ?? string.Empty };
                root.Add(field);

                var btnRow = new VisualElement();
                btnRow.style.flexDirection = FlexDirection.Row;
                btnRow.style.justifyContent = Justify.FlexEnd;
                btnRow.style.marginTop = 10;

                var cancelBtn = new Button(Close) { text = "취소" };
                var okBtn = new Button(() =>
                {
                    string v = (field.value ?? string.Empty).Trim();
                    Close();
                    _onConfirm?.Invoke(v);
                })
                { text = "확인" };
                okBtn.style.marginLeft = 6;
                btnRow.Add(cancelBtn);
                btnRow.Add(okBtn);
                root.Add(btnRow);
            }
        }
    }
}
