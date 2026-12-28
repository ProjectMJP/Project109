using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GameItem.Types;
using Project109.ModContentEditor.Core.IO;
using Project109.ModContentEditor.Core.Yaml;

namespace Project109.ModContentEditor.Core.Workspace
{
    /// <summary>
    /// 다중 모드(Core + 유저 모드)를 독립적으로 적재하고 오버라이드 출처·다국어 키 마스킹·
    /// Dirty 개별 저장·CRUD를 관리하는 도메인 저장소입니다.
    /// UnityEditor 및 L3 Managers(ModLoader, LocalizationManager)에 의존하지 않습니다.
    /// </summary>
    public sealed class ModWorkspaceRepository
    {
        public const string CoreModId = "Core";

        private static readonly Regex QuotedStringRegex =
            new Regex("\"([^\"\\\\\\r\\n]+)\"|'([^'\\\\\\r\\n]+)'", RegexOptions.Compiled);

        private readonly IModFileSystem _fs;
        private readonly IYamlDocumentStore _store;

        public string CoreModRoot { get; private set; }
        public string UserModsRoot { get; private set; }
        public string ActiveModId { get; private set; } = CoreModId;

        private readonly List<ModLayerInfo> _layers = new List<ModLayerInfo>();
        private readonly Dictionary<string, ModLayerInfo> _layerMap = new Dictionary<string, ModLayerInfo>(StringComparer.Ordinal);

        // 모드별 레코드 저장소 (ModId -> (Id -> ModRecord))
        private readonly Dictionary<string, Dictionary<string, ModRecord<CardData>>> _cardsByMod =
            new Dictionary<string, Dictionary<string, ModRecord<CardData>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, ModRecord<NPCUnitData>>> _unitsByMod =
            new Dictionary<string, Dictionary<string, ModRecord<NPCUnitData>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, ModRecord<CardUpgradeOptionData>>> _upgradesByMod =
            new Dictionary<string, Dictionary<string, ModRecord<CardUpgradeOptionData>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, ModRecord<DialogueData>>> _dialoguesByMod =
            new Dictionary<string, Dictionary<string, ModRecord<DialogueData>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, ModRecord<NarrativeFlagData>>> _narrativeFlagsByMod =
            new Dictionary<string, Dictionary<string, ModRecord<NarrativeFlagData>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, ModRecord<DialogueRouteData>>> _dialogueRoutesByMod =
            new Dictionary<string, Dictionary<string, ModRecord<DialogueRouteData>>>(StringComparer.Ordinal);

        // 모드별 보조 메타데이터 (태그, 이펙트, 키워드, Choice/Predicate Lua, 유물/상호작용 ID, 다국어 키 -> 출처 파일명)
        private readonly Dictionary<string, HashSet<string>> _cardTagsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _effectsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _keywordsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _choiceScriptsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _predicateScriptsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _relicIdsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _battleIdsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _interactableIdsByMod =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _weaponClassesByMod =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _weaponClassDisplayNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> _locKeysByMod =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        private readonly HashSet<string> _enemyReferencedCardIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _loadErrors = new List<string>();
        private readonly ModLuaDraftStore _luaDrafts = new ModLuaDraftStore();

        public IModFileSystem FileSystem => _fs;
        public IYamlDocumentStore DocumentStore => _store;
        public IReadOnlyList<ModLayerInfo> Layers => _layers;
        public IReadOnlyList<string> LoadErrors => _loadErrors;
        public ISet<string> EnemyReferencedCardIds => _enemyReferencedCardIds;
        public ModLuaDraftStore LuaDrafts => _luaDrafts;

        public ModLayerInfo ActiveLayer =>
            _layerMap.TryGetValue(ActiveModId ?? CoreModId, out ModLayerInfo layer)
                ? layer
                : (_layers.Count > 0 ? _layers[0] : null);

        public bool IsActiveModCore => string.Equals(ActiveModId, CoreModId, StringComparison.Ordinal);

        public ModWorkspaceRepository(IModFileSystem fileSystem, IYamlDocumentStore documentStore)
        {
            _fs = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
            _store = documentStore ?? throw new ArgumentNullException(nameof(documentStore));
        }

        public void LoadAll(string coreModRoot, string userModsRoot, string preferredActiveModId = null)
        {
            CoreModRoot = coreModRoot;
            UserModsRoot = userModsRoot;

            _layers.Clear();
            _layerMap.Clear();
            _cardsByMod.Clear();
            _unitsByMod.Clear();
            _upgradesByMod.Clear();
            _dialoguesByMod.Clear();
            _narrativeFlagsByMod.Clear();
            _dialogueRoutesByMod.Clear();
            _cardTagsByMod.Clear();
            _effectsByMod.Clear();
            _keywordsByMod.Clear();
            _choiceScriptsByMod.Clear();
            _predicateScriptsByMod.Clear();
            _relicIdsByMod.Clear();
            _battleIdsByMod.Clear();
            _interactableIdsByMod.Clear();
            _weaponClassesByMod.Clear();
            _weaponClassDisplayNames.Clear();
            _locKeysByMod.Clear();
            _enemyReferencedCardIds.Clear();
            _loadErrors.Clear();
            _luaDrafts.Clear();

            int order = 0;
            if (!string.IsNullOrEmpty(coreModRoot) && _fs.DirectoryExists(coreModRoot))
            {
                AddLayer(new ModLayerInfo(CoreModId, coreModRoot, true, order++));
            }

            if (!string.IsNullOrEmpty(userModsRoot) && _fs.DirectoryExists(userModsRoot))
            {
                // ModLoader와 동일하게 폴더명 기준 StringComparer.Ordinal 오름차순 정렬
                string[] dirs = _fs.GetDirectories(userModsRoot)
                    .OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal)
                    .ToArray();

                for (int i = 0; i < dirs.Length; i++)
                {
                    string dir = dirs[i];
                    string modId = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(modId) || string.Equals(modId, CoreModId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!_layerMap.ContainsKey(modId))
                    {
                        AddLayer(new ModLayerInfo(modId, dir, false, order++));
                    }
                }
            }

            for (int i = 0; i < _layers.Count; i++)
            {
                LoadSingleLayer(_layers[i]);
            }

            if (!string.IsNullOrEmpty(preferredActiveModId) && _layerMap.ContainsKey(preferredActiveModId))
            {
                ActiveModId = preferredActiveModId;
            }
            else if (_layerMap.ContainsKey(CoreModId))
            {
                ActiveModId = CoreModId;
            }
            else if (_layers.Count > 0)
            {
                ActiveModId = _layers[0].ModId;
            }

            RefreshEnemyReferencedCardIds();
            RefreshAllOverrideMetadata();
        }

        public void SetActiveMod(string modId)
        {
            if (string.IsNullOrEmpty(modId) || !_layerMap.ContainsKey(modId))
            {
                return;
            }

            ActiveModId = modId;
            RefreshAllOverrideMetadata();
        }

        public ModLayerInfo CreateUserMod(string modName)
        {
            string trimmed = (modName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                throw new ArgumentException("모드 이름이 비어 있습니다.", nameof(modName));
            }

            if (string.Equals(trimmed, CoreModId, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("'Core' 이름은 예약되어 있습니다.", nameof(modName));
            }

            if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArgumentException("모드 이름에 사용할 수 없는 문자가 포함되어 있습니다.", nameof(modName));
            }

            if (string.IsNullOrEmpty(UserModsRoot))
            {
                throw new InvalidOperationException("UserModsRoot 경로가 설정되지 않았습니다.");
            }

            string modRoot = Path.Combine(UserModsRoot, trimmed);
            _fs.EnsureDirectory(modRoot);
            _fs.EnsureDirectory(Path.Combine(modRoot, "YAML", "Cards"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "YAML", "Enemies"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "YAML", "Dialogues"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "YAML", "NarrativeFlags"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "YAML", "DialogueRoutes"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "Scripts", "Cards"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "Scripts", "Enemies"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "Scripts", "Choices"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "Scripts", "Predicates"));
            _fs.EnsureDirectory(Path.Combine(modRoot, "Icons", "Cards"));

            LoadAll(CoreModRoot, UserModsRoot, trimmed);
            return _layerMap.TryGetValue(trimmed, out ModLayerInfo info) ? info : null;
        }

        public ModLayerInfo GetLayer(string modId)
        {
            return !string.IsNullOrEmpty(modId) && _layerMap.TryGetValue(modId, out ModLayerInfo layer) ? layer : null;
        }

        public List<ModRecord<CardData>> GetCardsForActiveMod(bool includeInheritedLowerLayers)
        {
            return GetEffectiveRecords(_cardsByMod, includeInheritedLowerLayers);
        }

        public List<ModRecord<NPCUnitData>> GetUnitsForActiveMod(bool includeInheritedLowerLayers)
        {
            return GetEffectiveRecords(_unitsByMod, includeInheritedLowerLayers);
        }

        public List<ModRecord<DialogueData>> GetDialoguesForActiveMod(bool includeInheritedLowerLayers)
        {
            return GetEffectiveRecords(_dialoguesByMod, includeInheritedLowerLayers);
        }

        public List<ModRecord<NarrativeFlagData>> GetNarrativeFlagsForActiveMod(bool includeInheritedLowerLayers)
        {
            return GetEffectiveRecords(_narrativeFlagsByMod, includeInheritedLowerLayers);
        }

        public List<ModRecord<DialogueRouteData>> GetDialogueRoutesForActiveMod(bool includeInheritedLowerLayers)
        {
            return GetEffectiveRecords(_dialogueRoutesByMod, includeInheritedLowerLayers);
        }

        public List<ModRecord<CardData>> GetAllCardRecordsInMod(string modId)
        {
            if (!_cardsByMod.TryGetValue(modId, out var dict)) return new List<ModRecord<CardData>>();
            return dict.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        }

        public List<ModRecord<NPCUnitData>> GetAllUnitRecordsInMod(string modId)
        {
            if (!_unitsByMod.TryGetValue(modId, out var dict)) return new List<ModRecord<NPCUnitData>>();
            return dict.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        }

        public List<ModRecord<DialogueData>> GetAllDialogueRecordsInMod(string modId)
        {
            if (!_dialoguesByMod.TryGetValue(modId, out var dict)) return new List<ModRecord<DialogueData>>();
            return dict.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        }

        public List<ModRecord<NarrativeFlagData>> GetAllNarrativeFlagRecordsInMod(string modId)
        {
            if (!_narrativeFlagsByMod.TryGetValue(modId, out var dict)) return new List<ModRecord<NarrativeFlagData>>();
            return dict.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        }

        public List<ModRecord<DialogueRouteData>> GetAllDialogueRouteRecordsInMod(string modId)
        {
            if (!_dialogueRoutesByMod.TryGetValue(modId, out var dict)) return new List<ModRecord<DialogueRouteData>>();
            return dict.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// 활성 모드까지 병합된 공용 CardUpgradeOptionData 풀(YAML/CardUpgrades/*.yaml)을 반환합니다.
        /// </summary>
        public List<CardUpgradeOptionData> GetMergedCardUpgradesUpToActiveMod()
        {
            ModLayerInfo active = ActiveLayer;
            int maxOrder = active != null ? active.OrderIndex : int.MaxValue;
            var merged = new Dictionary<string, CardUpgradeOptionData>(StringComparer.Ordinal);

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;

                if (_upgradesByMod.TryGetValue(layer.ModId, out var dict))
                {
                    foreach (var kvp in dict)
                    {
                        if (kvp.Value != null && kvp.Value.Data != null)
                        {
                            merged[kvp.Key] = kvp.Value.Data;
                        }
                    }
                }
            }

            return merged.Values.OrderBy(o => o.upgradeId, StringComparer.Ordinal).ToList();
        }

        public HashSet<string> GetMergedCardTagsUpToMod(string modId)
        {
            return GetMergedStringSet(_cardTagsByMod, modId, StringComparer.OrdinalIgnoreCase);
        }

        public HashSet<string> GetMergedEffectIdsUpToMod(string modId)
        {
            return GetMergedStringSet(_effectsByMod, modId, StringComparer.OrdinalIgnoreCase);
        }

        public HashSet<string> GetMergedKeywordIdsUpToMod(string modId)
        {
            return GetMergedStringSet(_keywordsByMod, modId, StringComparer.OrdinalIgnoreCase);
        }

        public HashSet<string> GetMergedChoiceScriptsUpToMod(string modId)
        {
            return GetMergedStringSet(_choiceScriptsByMod, modId, StringComparer.OrdinalIgnoreCase);
        }

        public HashSet<string> GetMergedPredicateScriptsUpToMod(string modId)
        {
            return GetMergedStringSet(_predicateScriptsByMod, modId, StringComparer.OrdinalIgnoreCase);
        }

        public HashSet<string> GetMergedRelicIdsUpToMod(string modId)
        {
            return GetMergedStringSet(_relicIdsByMod, modId, StringComparer.Ordinal);
        }

        public HashSet<string> GetMergedBattleIdsUpToMod(string modId)
        {
            return GetMergedStringSet(_battleIdsByMod, modId, StringComparer.Ordinal);
        }

        /// <summary>
        /// 지정한 모드(modId)까지 누적된 무기군 키 목록을 Core -> 유저 모드 결정론 순서로 반환합니다.
        /// (YAML/WeaponClasses/*.yaml 및 YAML/StarterKits/*.yaml 기반; 최소 테스트 워크스페이스에
        /// Core WeaponClasses가 비어 있으면 표준 Core 6종을 폴백 제공합니다.)
        /// </summary>
        public List<string> GetMergedWeaponClassesUpToMod(string modId)
        {
            ModLayerInfo target = GetLayer(modId);
            int maxOrder = target != null ? target.OrderIndex : int.MaxValue;
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            bool hasCoreWeaponClassYaml = _weaponClassesByMod.TryGetValue(CoreModId, out var coreList) && coreList != null && coreList.Count > 0;
            if (!hasCoreWeaponClassYaml)
            {
                string[] fallbackCore = { WeaponClassRegistry.CommonKey, "Sword", "Dagger", "Spear", "Gauntlet", "Bow" };
                for (int i = 0; i < fallbackCore.Length; i++)
                {
                    if (seen.Add(fallbackCore[i])) result.Add(fallbackCore[i]);
                }
            }

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;
                if (_weaponClassesByMod.TryGetValue(layer.ModId, out var list) && list != null)
                {
                    for (int j = 0; j < list.Count; j++)
                    {
                        string key = list[j];
                        if (!string.IsNullOrEmpty(key) && seen.Add(key))
                        {
                            result.Add(key);
                        }
                    }
                }
            }

            if (seen.Add(WeaponClassRegistry.CommonKey))
            {
                result.Insert(0, WeaponClassRegistry.CommonKey);
            }

            return result;
        }

        public string GetWeaponClassDisplayName(string weaponClassKey)
        {
            string normalized = WeaponClassRegistry.NormalizeKey(weaponClassKey);
            if (string.IsNullOrEmpty(normalized))
            {
                return WeaponClassRegistry.GetDisplayName(WeaponClassRegistry.CommonKey);
            }

            if (WeaponClassRegistry.IsRegistered(normalized))
            {
                return WeaponClassRegistry.GetDisplayName(normalized);
            }

            if (_weaponClassDisplayNames.TryGetValue(normalized, out string displayName) &&
                !string.IsNullOrWhiteSpace(displayName))
            {
                return displayName;
            }

            return WeaponClassRegistry.GetDisplayName(normalized);
        }

        public HashSet<string> GetMergedCardIdsUpToMod(string modId)
        {
            ModLayerInfo target = GetLayer(modId);
            int maxOrder = target != null ? target.OrderIndex : int.MaxValue;
            var merged = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;
                if (_cardsByMod.TryGetValue(layer.ModId, out var dict))
                {
                    foreach (string id in dict.Keys)
                    {
                        merged.Add(id);
                    }
                }
            }

            return merged;
        }

        public Dictionary<string, DialogueData> GetMergedDialoguesUpToMod(string modId)
        {
            ModLayerInfo target = GetLayer(modId);
            int maxOrder = target != null ? target.OrderIndex : int.MaxValue;
            var merged = new Dictionary<string, DialogueData>(StringComparer.Ordinal);

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;
                if (_dialoguesByMod.TryGetValue(layer.ModId, out var dict))
                {
                    foreach (var kvp in dict)
                    {
                        if (kvp.Value != null && kvp.Value.Data != null)
                        {
                            merged[kvp.Key] = kvp.Value.Data;
                        }
                    }
                }
            }

            return merged;
        }

        public Dictionary<string, NarrativeFlagData> GetMergedNarrativeFlagsUpToMod(string modId)
        {
            ModLayerInfo target = GetLayer(modId);
            int maxOrder = target != null ? target.OrderIndex : int.MaxValue;
            var merged = new Dictionary<string, NarrativeFlagData>(StringComparer.Ordinal);

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;
                if (_narrativeFlagsByMod.TryGetValue(layer.ModId, out var dict))
                {
                    foreach (var kvp in dict)
                    {
                        if (kvp.Value != null && kvp.Value.Data != null)
                        {
                            merged[kvp.Key] = kvp.Value.Data;
                        }
                    }
                }
            }

            return merged;
        }

        public Dictionary<string, DialogueRouteData> GetMergedDialogueRoutesUpToMod(string modId)
        {
            ModLayerInfo target = GetLayer(modId);
            int maxOrder = target != null ? target.OrderIndex : int.MaxValue;
            var merged = new Dictionary<string, DialogueRouteData>(StringComparer.Ordinal);

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;
                if (_dialogueRoutesByMod.TryGetValue(layer.ModId, out var dict))
                {
                    foreach (var kvp in dict)
                    {
                        if (kvp.Value != null && kvp.Value.Data != null)
                        {
                            kvp.Value.Data.modLoadOrder = layer.OrderIndex;
                            kvp.Value.Data.sourceModId = layer.ModId;
                            merged[kvp.Key] = kvp.Value.Data;
                        }
                    }
                }
            }

            return merged;
        }

        public List<string> CollectKnownRouteTargetKeys(string modId = null)
        {
            var set = new HashSet<string>(StringComparer.Ordinal)
            {
                "Hideout_Witch_MemoryAltar",
                "Hideout_Guide",
                "Hideout_Ascetic"
            };

            string effectiveMod = string.IsNullOrEmpty(modId) ? ActiveModId : modId;
            foreach (string id in GetMergedStringSet(_interactableIdsByMod, effectiveMod, StringComparer.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(id)) set.Add(id);
            }

            foreach (DialogueRouteData route in GetMergedDialogueRoutesUpToMod(effectiveMod).Values)
            {
                if (route != null && !string.IsNullOrWhiteSpace(route.targetKey))
                {
                    set.Add(route.targetKey.Trim());
                }
            }

            return set.OrderBy(k => k, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// 기존 Dialogues의 화자명과 Enemies 목록(displayName/unitId)을 합쳐 자동완성 후보 목록을 수집합니다.
        /// </summary>
        public List<string> CollectKnownSpeakerNames()
        {
            var set = new HashSet<string>(StringComparer.Ordinal)
            {
                "플레이어"
            };

            foreach (var modDict in _dialoguesByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec?.Data?.nodes == null) continue;
                    for (int i = 0; i < rec.Data.nodes.Count; i++)
                    {
                        DialogueNode node = rec.Data.nodes[i];
                        if (node != null && !string.IsNullOrWhiteSpace(node.speakerName))
                        {
                            set.Add(node.speakerName.Trim());
                        }
                    }
                }
            }

            foreach (var modDict in _unitsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec?.Data == null) continue;
                    if (!string.IsNullOrWhiteSpace(rec.Data.displayName))
                    {
                        set.Add(rec.Data.displayName.Trim());
                    }
                    else if (!string.IsNullOrWhiteSpace(rec.Data.unitId))
                    {
                        set.Add(rec.Data.unitId.Trim());
                    }
                }
            }

            return set.OrderBy(s => s, StringComparer.Ordinal).ToList();
        }

        public Dictionary<string, string> GetMergedLocalizationSourcesUpToMod(string modId)
        {
            ModLayerInfo target = GetLayer(modId);
            int maxOrder = target != null ? target.OrderIndex : int.MaxValue;
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;

                if (_locKeysByMod.TryGetValue(layer.ModId, out var keys))
                {
                    foreach (var kvp in keys)
                    {
                        merged[kvp.Key] = kvp.Value;
                    }
                }
            }

            return merged;
        }

        public List<string> CollectKnownUnitClassNames()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var modDict in _unitsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec?.Data != null && !string.IsNullOrWhiteSpace(rec.Data.className))
                    {
                        set.Add(rec.Data.className.Trim());
                    }
                }
            }

            return set.OrderBy(s => s, StringComparer.Ordinal).ToList();
        }

        public ModRecord<CardData> AddNewCard(CardData cardData)
        {
            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (cardData == null || string.IsNullOrWhiteSpace(cardData.cardName))
                throw new ArgumentException("cardName이 비어 있습니다.", nameof(cardData));

            var dict = GetOrCreateDict(_cardsByMod, active.ModId);
            string targetPath = Path.Combine(active.RootPath, "YAML", "Cards", cardData.cardName + ".yaml");
            var record = new ModRecord<CardData>(
                cardData.cardName,
                active.ModId,
                targetPath,
                cardData,
                string.Empty,
                DateTime.MinValue)
            {
                IsNewUnsaved = true
            };

            dict[record.Id] = record;
            RefreshAllOverrideMetadata();
            return record;
        }

        public ModRecord<NPCUnitData> AddNewUnit(NPCUnitData unitData)
        {
            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (unitData == null || string.IsNullOrWhiteSpace(unitData.unitId))
                throw new ArgumentException("unitId가 비어 있습니다.", nameof(unitData));

            var dict = GetOrCreateDict(_unitsByMod, active.ModId);
            string targetPath = Path.Combine(active.RootPath, "YAML", "Enemies", unitData.unitId + ".yaml");
            var record = new ModRecord<NPCUnitData>(
                unitData.unitId,
                active.ModId,
                targetPath,
                unitData,
                string.Empty,
                DateTime.MinValue)
            {
                IsNewUnsaved = true
            };

            dict[record.Id] = record;
            RefreshAllOverrideMetadata();
            return record;
        }

        public ModRecord<DialogueData> AddNewDialogue(DialogueData dialogueData)
        {
            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (dialogueData == null || string.IsNullOrWhiteSpace(dialogueData.dialogueID))
                throw new ArgumentException("dialogueID가 비어 있습니다.", nameof(dialogueData));

            var dict = GetOrCreateDict(_dialoguesByMod, active.ModId);
            string targetPath = Path.Combine(active.RootPath, "YAML", "Dialogues", dialogueData.dialogueID + ".yaml");
            var record = new ModRecord<DialogueData>(
                dialogueData.dialogueID,
                active.ModId,
                targetPath,
                dialogueData,
                string.Empty,
                DateTime.MinValue)
            {
                IsNewUnsaved = true
            };

            dict[record.Id] = record;
            RefreshAllOverrideMetadata();
            return record;
        }

        public ModRecord<NarrativeFlagData> AddNewNarrativeFlag(NarrativeFlagData flagData)
        {
            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (flagData == null || string.IsNullOrWhiteSpace(flagData.flagId))
                throw new ArgumentException("flagId가 비어 있습니다.", nameof(flagData));

            var dict = GetOrCreateDict(_narrativeFlagsByMod, active.ModId);
            string targetPath = Path.Combine(active.RootPath, "YAML", "NarrativeFlags", flagData.flagId + ".yaml");
            var record = new ModRecord<NarrativeFlagData>(
                flagData.flagId,
                active.ModId,
                targetPath,
                flagData,
                string.Empty,
                DateTime.MinValue)
            {
                IsNewUnsaved = true
            };

            dict[record.Id] = record;
            RefreshAllOverrideMetadata();
            return record;
        }

        public ModRecord<DialogueRouteData> AddNewDialogueRoute(DialogueRouteData routeData)
        {
            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (routeData == null || string.IsNullOrWhiteSpace(routeData.routeId))
                throw new ArgumentException("routeId가 비어 있습니다.", nameof(routeData));

            routeData.modLoadOrder = active.OrderIndex;
            routeData.sourceModId = active.ModId;

            var dict = GetOrCreateDict(_dialogueRoutesByMod, active.ModId);
            string targetPath = Path.Combine(active.RootPath, "YAML", "DialogueRoutes", routeData.routeId + ".yaml");
            var record = new ModRecord<DialogueRouteData>(
                routeData.routeId,
                active.ModId,
                targetPath,
                routeData,
                string.Empty,
                DateTime.MinValue)
            {
                IsNewUnsaved = true
            };

            dict[record.Id] = record;
            RefreshAllOverrideMetadata();
            return record;
        }

        public ModRecord<CardData> DuplicateCardInActiveMod(ModRecord<CardData> source, string newCardName)
        {
            if (source == null || source.Data == null) throw new ArgumentNullException(nameof(source));
            string yaml = _store.Serialize(source.Data);
            CardData cloned = _store.Deserialize<CardData>(yaml);
            cloned.cardName = newCardName;
            return AddNewCard(cloned);
        }

        public ModRecord<NPCUnitData> DuplicateUnitInActiveMod(ModRecord<NPCUnitData> source, string newUnitId)
        {
            if (source == null || source.Data == null) throw new ArgumentNullException(nameof(source));
            string yaml = _store.Serialize(source.Data);
            NPCUnitData cloned = _store.Deserialize<NPCUnitData>(yaml);
            cloned.unitId = newUnitId;
            return AddNewUnit(cloned);
        }

        public ModRecord<DialogueData> DuplicateDialogueInActiveMod(ModRecord<DialogueData> source, string newDialogueId)
        {
            if (source == null || source.Data == null) throw new ArgumentNullException(nameof(source));
            string yaml = _store.Serialize(source.Data);
            DialogueData cloned = _store.Deserialize<DialogueData>(yaml);
            cloned.dialogueID = newDialogueId;
            return AddNewDialogue(cloned);
        }

        public ModRecord<NarrativeFlagData> DuplicateNarrativeFlagInActiveMod(ModRecord<NarrativeFlagData> source, string newFlagId)
        {
            if (source == null || source.Data == null) throw new ArgumentNullException(nameof(source));
            string yaml = _store.Serialize(source.Data);
            NarrativeFlagData cloned = _store.Deserialize<NarrativeFlagData>(yaml);
            cloned.flagId = newFlagId;
            return AddNewNarrativeFlag(cloned);
        }

        public ModRecord<DialogueRouteData> DuplicateDialogueRouteInActiveMod(ModRecord<DialogueRouteData> source, string newRouteId)
        {
            if (source == null || source.Data == null) throw new ArgumentNullException(nameof(source));
            string yaml = _store.Serialize(source.Data);
            DialogueRouteData cloned = _store.Deserialize<DialogueRouteData>(yaml);
            cloned.routeId = newRouteId;
            return AddNewDialogueRoute(cloned);
        }

        public ModRecord<CardData> CreateCardOverrideInActiveMod(ModRecord<CardData> lowerLayerRecord)
        {
            if (lowerLayerRecord == null || lowerLayerRecord.Data == null)
                throw new ArgumentNullException(nameof(lowerLayerRecord));

            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (string.Equals(lowerLayerRecord.ModId, active.ModId, StringComparison.Ordinal))
                return lowerLayerRecord;

            string yaml = _store.Serialize(lowerLayerRecord.Data);
            CardData cloned = _store.Deserialize<CardData>(yaml);
            string targetPath = Path.Combine(active.RootPath, "YAML", "Cards", cloned.cardName + ".yaml");
            _store.Save(_fs, targetPath, cloned);

            var dict = GetOrCreateDict(_cardsByMod, active.ModId);
            var newRecord = new ModRecord<CardData>(
                cloned.cardName,
                active.ModId,
                targetPath,
                cloned,
                _store.Serialize(cloned),
                _fs.GetLastWriteTimeUtc(targetPath));

            dict[newRecord.Id] = newRecord;
            RefreshAllOverrideMetadata();
            return newRecord;
        }

        public ModRecord<NPCUnitData> CreateUnitOverrideInActiveMod(ModRecord<NPCUnitData> lowerLayerRecord)
        {
            if (lowerLayerRecord == null || lowerLayerRecord.Data == null)
                throw new ArgumentNullException(nameof(lowerLayerRecord));

            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (string.Equals(lowerLayerRecord.ModId, active.ModId, StringComparison.Ordinal))
                return lowerLayerRecord;

            string yaml = _store.Serialize(lowerLayerRecord.Data);
            NPCUnitData cloned = _store.Deserialize<NPCUnitData>(yaml);
            string targetPath = Path.Combine(active.RootPath, "YAML", "Enemies", cloned.unitId + ".yaml");
            _store.Save(_fs, targetPath, cloned);

            var dict = GetOrCreateDict(_unitsByMod, active.ModId);
            var newRecord = new ModRecord<NPCUnitData>(
                cloned.unitId,
                active.ModId,
                targetPath,
                cloned,
                _store.Serialize(cloned),
                _fs.GetLastWriteTimeUtc(targetPath));

            dict[newRecord.Id] = newRecord;
            RefreshAllOverrideMetadata();
            return newRecord;
        }

        public ModRecord<DialogueData> CreateDialogueOverrideInActiveMod(ModRecord<DialogueData> lowerLayerRecord)
        {
            if (lowerLayerRecord == null || lowerLayerRecord.Data == null)
                throw new ArgumentNullException(nameof(lowerLayerRecord));

            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (string.Equals(lowerLayerRecord.ModId, active.ModId, StringComparison.Ordinal))
                return lowerLayerRecord;

            string yaml = _store.Serialize(lowerLayerRecord.Data);
            DialogueData cloned = _store.Deserialize<DialogueData>(yaml);
            string targetPath = Path.Combine(active.RootPath, "YAML", "Dialogues", cloned.dialogueID + ".yaml");
            _store.Save(_fs, targetPath, cloned);

            var dict = GetOrCreateDict(_dialoguesByMod, active.ModId);
            var newRecord = new ModRecord<DialogueData>(
                cloned.dialogueID,
                active.ModId,
                targetPath,
                cloned,
                _store.Serialize(cloned),
                _fs.GetLastWriteTimeUtc(targetPath));

            dict[newRecord.Id] = newRecord;
            RefreshAllOverrideMetadata();
            return newRecord;
        }

        public ModRecord<NarrativeFlagData> CreateNarrativeFlagOverrideInActiveMod(ModRecord<NarrativeFlagData> lowerLayerRecord)
        {
            if (lowerLayerRecord == null || lowerLayerRecord.Data == null)
                throw new ArgumentNullException(nameof(lowerLayerRecord));

            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (string.Equals(lowerLayerRecord.ModId, active.ModId, StringComparison.Ordinal))
                return lowerLayerRecord;

            string yaml = _store.Serialize(lowerLayerRecord.Data);
            NarrativeFlagData cloned = _store.Deserialize<NarrativeFlagData>(yaml);
            string targetPath = Path.Combine(active.RootPath, "YAML", "NarrativeFlags", cloned.flagId + ".yaml");
            _store.Save(_fs, targetPath, cloned);

            var dict = GetOrCreateDict(_narrativeFlagsByMod, active.ModId);
            var newRecord = new ModRecord<NarrativeFlagData>(
                cloned.flagId,
                active.ModId,
                targetPath,
                cloned,
                _store.Serialize(cloned),
                _fs.GetLastWriteTimeUtc(targetPath));

            dict[newRecord.Id] = newRecord;
            RefreshAllOverrideMetadata();
            return newRecord;
        }

        public ModRecord<DialogueRouteData> CreateDialogueRouteOverrideInActiveMod(ModRecord<DialogueRouteData> lowerLayerRecord)
        {
            if (lowerLayerRecord == null || lowerLayerRecord.Data == null)
                throw new ArgumentNullException(nameof(lowerLayerRecord));

            ModLayerInfo active = ActiveLayer;
            if (active == null) throw new InvalidOperationException("활성 모드가 없습니다.");
            if (string.Equals(lowerLayerRecord.ModId, active.ModId, StringComparison.Ordinal))
                return lowerLayerRecord;

            string yaml = _store.Serialize(lowerLayerRecord.Data);
            DialogueRouteData cloned = _store.Deserialize<DialogueRouteData>(yaml);
            cloned.modLoadOrder = active.OrderIndex;
            cloned.sourceModId = active.ModId;
            string targetPath = Path.Combine(active.RootPath, "YAML", "DialogueRoutes", cloned.routeId + ".yaml");
            _store.Save(_fs, targetPath, cloned);

            var dict = GetOrCreateDict(_dialogueRoutesByMod, active.ModId);
            var newRecord = new ModRecord<DialogueRouteData>(
                cloned.routeId,
                active.ModId,
                targetPath,
                cloned,
                _store.Serialize(cloned),
                _fs.GetLastWriteTimeUtc(targetPath));

            dict[newRecord.Id] = newRecord;
            RefreshAllOverrideMetadata();
            return newRecord;
        }

        public void DeleteCard(ModRecord<CardData> record, bool deleteCompanionLua = false, bool deleteCompanionIcon = false)
        {
            if (record == null) return;
            DeleteRecordInternal(_cardsByMod, record);

            ModLayerInfo layer = GetLayer(record.ModId);
            if (layer != null)
            {
                if (deleteCompanionLua)
                {
                    string luaPath = Path.Combine(layer.RootPath, "Scripts", "Cards", record.Id + ".lua");
                    _fs.DeleteFile(luaPath);
                }

                if (deleteCompanionIcon)
                {
                    string iconPath = Path.Combine(layer.RootPath, "Icons", "Cards", record.Id + ".png");
                    _fs.DeleteFile(iconPath);
                }
            }

            RefreshAllOverrideMetadata();
        }

        public void DeleteUnit(ModRecord<NPCUnitData> record, bool deleteCompanionLua = false)
        {
            if (record == null) return;
            DeleteRecordInternal(_unitsByMod, record);

            ModLayerInfo layer = GetLayer(record.ModId);
            if (layer != null && deleteCompanionLua)
            {
                string npcLua = Path.Combine(layer.RootPath, "Scripts", "NPCs", record.Id + ".lua");
                string enemyLua = Path.Combine(layer.RootPath, "Scripts", "Enemies", record.Id + ".lua");
                if (_fs.FileExists(npcLua)) _fs.DeleteFile(npcLua);
                if (_fs.FileExists(enemyLua)) _fs.DeleteFile(enemyLua);
            }

            RefreshEnemyReferencedCardIds();
            RefreshAllOverrideMetadata();
        }

        public void RevertCardOverride(ModRecord<CardData> overrideRecord)
        {
            DeleteCard(overrideRecord, deleteCompanionLua: false, deleteCompanionIcon: false);
        }

        public void RevertUnitOverride(ModRecord<NPCUnitData> overrideRecord)
        {
            DeleteUnit(overrideRecord, deleteCompanionLua: false);
        }

        public void DeleteDialogue(ModRecord<DialogueData> record)
        {
            if (record == null) return;
            DeleteRecordInternal(_dialoguesByMod, record);
            RefreshAllOverrideMetadata();
        }

        public void RevertDialogueOverride(ModRecord<DialogueData> overrideRecord)
        {
            DeleteDialogue(overrideRecord);
        }

        public void DeleteNarrativeFlag(ModRecord<NarrativeFlagData> record)
        {
            if (record == null) return;
            DeleteRecordInternal(_narrativeFlagsByMod, record);
            RefreshAllOverrideMetadata();
        }

        public void RevertNarrativeFlagOverride(ModRecord<NarrativeFlagData> overrideRecord)
        {
            DeleteNarrativeFlag(overrideRecord);
        }

        public void DeleteDialogueRoute(ModRecord<DialogueRouteData> record)
        {
            if (record == null) return;
            DeleteRecordInternal(_dialogueRoutesByMod, record);
            RefreshAllOverrideMetadata();
        }

        public void RevertDialogueRouteOverride(ModRecord<DialogueRouteData> overrideRecord)
        {
            DeleteDialogueRoute(overrideRecord);
        }

        public void SaveRecord<T>(ModRecord<T> record) where T : class
        {
            if (record == null || record.Data == null) return;

            string yaml = _store.Serialize(record.Data);
            _fs.WriteAllText(record.FilePath, yaml);
            record.MarkClean(yaml, _fs.GetLastWriteTimeUtc(record.FilePath));
        }

        /// <summary>
        /// IsDirty == true인 레코드만 디스크에 개별 저장합니다 (무수정 파일 일괄 재저장 금지).
        /// </summary>
        public int SaveModifiedOnly()
        {
            int savedCount = 0;

            foreach (var modDict in _cardsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty)
                    {
                        SaveRecord(rec);
                        savedCount++;
                    }
                }
            }

            foreach (var modDict in _unitsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty)
                    {
                        SaveRecord(rec);
                        savedCount++;
                    }
                }
            }

            foreach (var modDict in _dialoguesByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty)
                    {
                        SaveRecord(rec);
                        savedCount++;
                    }
                }
            }

            foreach (var modDict in _narrativeFlagsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty)
                    {
                        SaveRecord(rec);
                        savedCount++;
                    }
                }
            }

            foreach (var modDict in _dialogueRoutesByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty)
                    {
                        SaveRecord(rec);
                        savedCount++;
                    }
                }
            }

            return savedCount;
        }

        public bool HasAnyDirtyRecords()
        {
            foreach (var modDict in _cardsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty) return true;
                }
            }

            foreach (var modDict in _unitsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty) return true;
                }
            }

            foreach (var modDict in _dialoguesByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty) return true;
                }
            }

            foreach (var modDict in _narrativeFlagsByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty) return true;
                }
            }

            foreach (var modDict in _dialogueRoutesByMod.Values)
            {
                foreach (var rec in modDict.Values)
                {
                    if (rec != null && rec.IsDirty) return true;
                }
            }

            return false;
        }

        public bool HasExternalFileModification<T>(ModRecord<T> record) where T : class
        {
            if (record == null || record.IsNewUnsaved || string.IsNullOrEmpty(record.FilePath))
            {
                return false;
            }

            if (!_fs.FileExists(record.FilePath))
            {
                return false;
            }

            DateTime diskWriteTime = _fs.GetLastWriteTimeUtc(record.FilePath);
            return diskWriteTime > record.LastLoadedWriteTimeUtc.AddSeconds(1);
        }

        public bool HasDuplicateIdInMod(string modId, bool isCard, string candidateId, string excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(modId) || string.IsNullOrWhiteSpace(candidateId))
            {
                return false;
            }

            if (isCard && _cardsByMod.TryGetValue(modId, out var cardDict))
            {
                foreach (string existingId in cardDict.Keys)
                {
                    if (!string.IsNullOrEmpty(excludeId) && string.Equals(existingId, excludeId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (string.Equals(existingId, candidateId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            else if (!isCard && _unitsByMod.TryGetValue(modId, out var unitDict))
            {
                foreach (string existingId in unitDict.Keys)
                {
                    if (!string.IsNullOrEmpty(excludeId) && string.Equals(existingId, excludeId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (string.Equals(existingId, candidateId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public bool HasDuplicateDialogueIdInMod(string modId, string candidateId, string excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(modId) || string.IsNullOrWhiteSpace(candidateId))
            {
                return false;
            }

            if (_dialoguesByMod.TryGetValue(modId, out var dlgDict))
            {
                foreach (string existingId in dlgDict.Keys)
                {
                    if (!string.IsNullOrEmpty(excludeId) && string.Equals(existingId, excludeId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (string.Equals(existingId, candidateId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public bool HasDuplicateNarrativeFlagIdInMod(string modId, string candidateId, string excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(modId) || string.IsNullOrWhiteSpace(candidateId))
            {
                return false;
            }

            if (_narrativeFlagsByMod.TryGetValue(modId, out var dict))
            {
                foreach (string existingId in dict.Keys)
                {
                    if (!string.IsNullOrEmpty(excludeId) && string.Equals(existingId, excludeId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (string.Equals(existingId, candidateId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public bool HasDuplicateDialogueRouteIdInMod(string modId, string candidateId, string excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(modId) || string.IsNullOrWhiteSpace(candidateId))
            {
                return false;
            }

            if (_dialogueRoutesByMod.TryGetValue(modId, out var dict))
            {
                foreach (string existingId in dict.Keys)
                {
                    if (!string.IsNullOrEmpty(excludeId) && string.Equals(existingId, excludeId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (string.Equals(existingId, candidateId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public void RegisterRenamedCard(string modId, string oldId, ModRecord<CardData> record)
        {
            var dict = GetOrCreateDict(_cardsByMod, modId);
            dict.Remove(oldId);
            dict[record.Id] = record;
            RefreshAllOverrideMetadata();
        }

        public void RegisterRenamedUnit(string modId, string oldId, ModRecord<NPCUnitData> record)
        {
            var dict = GetOrCreateDict(_unitsByMod, modId);
            dict.Remove(oldId);
            dict[record.Id] = record;
            RefreshEnemyReferencedCardIds();
            RefreshAllOverrideMetadata();
        }

        /// <summary>
        /// 인라인 Lua 스크립트 생성·저장 후 스크립트 인덱스(Choices/Predicates/적 참조 카드)를 경량 갱신합니다.
        /// </summary>
        public void RefreshLuaScriptIndices()
        {
            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                _cardTagsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "Scripts", "CardTags"), "*.lua");
                _choiceScriptsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "Scripts", "Choices"), "*.lua");
                _predicateScriptsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "Scripts", "Predicates"), "*.lua");
            }
            RefreshEnemyReferencedCardIds();
        }

        /// <summary>
        /// 지정 디렉터리(재귀)에서 기대 파일명과 대소문자 무시로 일치하는 실제 디스크 파일 경로를 탐색하여
        /// Windows 등 대소문자 비구분 OS에서도 정확한 대소문자 불일치 여부를 판별합니다.
        /// </summary>
        public bool TryFindLuaFileWithActualCase(
            string directoryPath,
            string expectedBaseName,
            out string actualFilePath,
            out string actualBaseName,
            out bool isCaseMismatch)
        {
            actualFilePath = string.Empty;
            actualBaseName = string.Empty;
            isCaseMismatch = false;

            if (string.IsNullOrWhiteSpace(directoryPath) || string.IsNullOrWhiteSpace(expectedBaseName))
            {
                return false;
            }

            string[] files = _fs.GetFiles(directoryPath, "*.lua", recursive: true);
            string fallbackPath = null;
            string fallbackBase = null;

            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                string baseName = Path.GetFileNameWithoutExtension(file);
                if (string.Equals(baseName, expectedBaseName, StringComparison.Ordinal))
                {
                    actualFilePath = file;
                    actualBaseName = baseName;
                    isCaseMismatch = false;
                    return true;
                }

                if (fallbackPath == null && string.Equals(baseName, expectedBaseName, StringComparison.OrdinalIgnoreCase))
                {
                    fallbackPath = file;
                    fallbackBase = baseName;
                }
            }

            if (fallbackPath != null)
            {
                actualFilePath = fallbackPath;
                actualBaseName = fallbackBase;
                isCaseMismatch = true;
                return true;
            }

            return false;
        }

        public string ResolveCardLuaPath(string modId, string cardId, out bool exists, out bool isCaseMismatch, out string actualBaseName)
        {
            isCaseMismatch = false;
            actualBaseName = string.Empty;
            ModLayerInfo layer = GetLayer(modId);
            if (layer == null || string.IsNullOrWhiteSpace(cardId))
            {
                exists = false;
                return string.Empty;
            }

            string cardsDir = Path.Combine(layer.RootPath, "Scripts", "Cards");
            if (TryFindLuaFileWithActualCase(cardsDir, cardId, out string actualPath, out actualBaseName, out isCaseMismatch))
            {
                exists = true;
                return actualPath;
            }

            exists = false;
            return Path.Combine(cardsDir, cardId + ".lua");
        }

        public string ResolveCardLuaPath(string modId, string cardId, out bool exists)
        {
            return ResolveCardLuaPath(modId, cardId, out exists, out _, out _);
        }

        /// <summary>
        /// 유닛 AI Lua 경로를 런타임 NPCUnitData.ResolveAndValidate와 동일한 순서(Scripts/NPCs -> Scripts/Enemies)로 탐색합니다.
        /// </summary>
        public string ResolveUnitLuaPath(string modId, string unitId, out bool exists, out bool isCaseMismatch, out string actualBaseName)
        {
            isCaseMismatch = false;
            actualBaseName = string.Empty;
            ModLayerInfo layer = GetLayer(modId);
            if (layer == null || string.IsNullOrWhiteSpace(unitId))
            {
                exists = false;
                return string.Empty;
            }

            string npcDir = Path.Combine(layer.RootPath, "Scripts", "NPCs");
            if (TryFindLuaFileWithActualCase(npcDir, unitId, out string npcActual, out actualBaseName, out isCaseMismatch))
            {
                exists = true;
                return npcActual;
            }

            string enemyDir = Path.Combine(layer.RootPath, "Scripts", "Enemies");
            if (TryFindLuaFileWithActualCase(enemyDir, unitId, out string enemyActual, out actualBaseName, out isCaseMismatch))
            {
                exists = true;
                return enemyActual;
            }

            exists = false;
            return Path.Combine(enemyDir, unitId + ".lua");
        }

        public string ResolveUnitLuaPath(string modId, string unitId, out bool exists)
        {
            return ResolveUnitLuaPath(modId, unitId, out exists, out _, out _);
        }

        /// <summary>
        /// Choice Lua 스크립트(Scripts/Choices/&lt;name&gt;.lua)를 대상 모드부터 하위(Core) 레이어 순으로 탐색합니다.
        /// 실제 디스크 파일명의 대소문자 불일치 여부 및 실제 소유 모드 ID(resolvedModId)도 함께 반환합니다.
        /// </summary>
        public string ResolveChoiceLuaPath(
            string modId,
            string scriptName,
            out bool exists,
            out bool isCaseMismatch,
            out string actualBaseName,
            out string resolvedModId)
        {
            isCaseMismatch = false;
            actualBaseName = string.Empty;
            resolvedModId = string.Empty;
            string trimmed = (scriptName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                exists = false;
                return string.Empty;
            }

            ModLayerInfo targetLayer = GetLayer(modId);
            int maxOrder = targetLayer != null ? targetLayer.OrderIndex : int.MaxValue;

            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) continue;

                string choicesDir = Path.Combine(layer.RootPath, "Scripts", "Choices");
                if (TryFindLuaFileWithActualCase(choicesDir, trimmed, out string actualPath, out actualBaseName, out isCaseMismatch))
                {
                    exists = true;
                    resolvedModId = layer.ModId;
                    return actualPath;
                }
            }

            exists = false;
            resolvedModId = targetLayer != null ? targetLayer.ModId : string.Empty;
            return targetLayer != null
                ? Path.Combine(targetLayer.RootPath, "Scripts", "Choices", trimmed + ".lua")
                : string.Empty;
        }

        public string ResolveChoiceLuaPath(string modId, string scriptName, out bool exists, out bool isCaseMismatch, out string actualBaseName)
        {
            return ResolveChoiceLuaPath(modId, scriptName, out exists, out isCaseMismatch, out actualBaseName, out _);
        }

        public string ResolveChoiceLuaPath(string modId, string scriptName, out bool exists)
        {
            return ResolveChoiceLuaPath(modId, scriptName, out exists, out _, out _, out _);
        }

        /// <summary>
        /// Dialogue Predicate Lua 스크립트(Scripts/Predicates/&lt;name&gt;.lua)를 대상 모드부터 하위(Core) 레이어 순으로 탐색합니다.
        /// 실제 디스크 파일명의 대소문자 불일치 여부 및 실제 소유 모드 ID(resolvedModId)도 함께 반환합니다.
        /// </summary>
        public string ResolvePredicateLuaPath(
            string modId,
            string scriptName,
            out bool exists,
            out bool isCaseMismatch,
            out string actualBaseName,
            out string resolvedModId)
        {
            isCaseMismatch = false;
            actualBaseName = string.Empty;
            resolvedModId = string.Empty;
            string trimmed = (scriptName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                exists = false;
                return string.Empty;
            }

            ModLayerInfo targetLayer = GetLayer(modId);
            int maxOrder = targetLayer != null ? targetLayer.OrderIndex : int.MaxValue;

            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) continue;

                string predDir = Path.Combine(layer.RootPath, "Scripts", "Predicates");
                if (TryFindLuaFileWithActualCase(predDir, trimmed, out string actualPath, out actualBaseName, out isCaseMismatch))
                {
                    exists = true;
                    resolvedModId = layer.ModId;
                    return actualPath;
                }
            }

            exists = false;
            resolvedModId = targetLayer != null ? targetLayer.ModId : string.Empty;
            return targetLayer != null
                ? Path.Combine(targetLayer.RootPath, "Scripts", "Predicates", trimmed + ".lua")
                : string.Empty;
        }

        public string ResolvePredicateLuaPath(string modId, string scriptName, out bool exists, out bool isCaseMismatch, out string actualBaseName)
        {
            return ResolvePredicateLuaPath(modId, scriptName, out exists, out isCaseMismatch, out actualBaseName, out _);
        }

        public string ResolvePredicateLuaPath(string modId, string scriptName, out bool exists)
        {
            return ResolvePredicateLuaPath(modId, scriptName, out exists, out _, out _, out _);
        }

        /// <summary>
        /// 활성 모드부터 하위(Core) 레이어 순으로 카드 아이콘을 탐색합니다. 미존재 시 Default.png 폴백 경로를 반환합니다.
        /// </summary>
        public string ResolveCardIconPath(string modId, string cardId, out bool isFallbackDefault)
        {
            ModLayerInfo start = GetLayer(modId);
            int maxOrder = start != null ? start.OrderIndex : int.MaxValue;

            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) continue;

                string candidate = Path.Combine(layer.RootPath, "Icons", "Cards", cardId + ".png");
                if (_fs.FileExists(candidate))
                {
                    isFallbackDefault = false;
                    return candidate;
                }
            }

            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) continue;

                string defaultCandidate = Path.Combine(layer.RootPath, "Icons", "Cards", "Default.png");
                if (_fs.FileExists(defaultCandidate))
                {
                    isFallbackDefault = true;
                    return defaultCandidate;
                }
            }

            isFallbackDefault = true;
            return string.Empty;
        }

        private void AddLayer(ModLayerInfo info)
        {
            _layers.Add(info);
            _layerMap[info.ModId] = info;
        }

        private void LoadSingleLayer(ModLayerInfo layer)
        {
            LoadDomainRecords(layer, Path.Combine("YAML", "Cards"), _cardsByMod, d => d.cardName);
            LoadDomainRecords(layer, Path.Combine("YAML", "Enemies"), _unitsByMod, d => d.unitId);
            LoadDomainRecords(layer, Path.Combine("YAML", "CardUpgrades"), _upgradesByMod, d => d.upgradeId);
            LoadDomainRecords(layer, Path.Combine("YAML", "Dialogues"), _dialoguesByMod, d => d.dialogueID);
            LoadDomainRecords(layer, Path.Combine("YAML", "NarrativeFlags"), _narrativeFlagsByMod, d => d.flagId);
            LoadDomainRecords(layer, Path.Combine("YAML", "DialogueRoutes"), _dialogueRoutesByMod, d => d.routeId);

            if (_dialogueRoutesByMod.TryGetValue(layer.ModId, out var routeDict))
            {
                foreach (var rec in routeDict.Values)
                {
                    if (rec?.Data != null)
                    {
                        rec.Data.modLoadOrder = layer.OrderIndex;
                        rec.Data.sourceModId = layer.ModId;
                    }
                }
            }

            _cardTagsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "Scripts", "CardTags"), "*.lua");
            _effectsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "YAML", "Effects"), "*.yaml");
            _keywordsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "YAML", "Keywords"), "*.yaml");
            _choiceScriptsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "Scripts", "Choices"), "*.lua");
            _predicateScriptsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "Scripts", "Predicates"), "*.lua");
            _relicIdsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "YAML", "Relics"), "*.yaml");
            _battleIdsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "YAML", "Battles"), "*.yaml");
            _interactableIdsByMod[layer.ModId] = CollectBaseNames(Path.Combine(layer.RootPath, "YAML", "Interactables"), "*.yaml");
            _weaponClassesByMod[layer.ModId] = LoadWeaponClassesForLayer(layer);
            _locKeysByMod[layer.ModId] = LoadLocalizationKeys(layer);
        }

        private List<string> LoadWeaponClassesForLayer(ModLayerInfo layer)
        {
            var classes = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddClass(string rawKey, string displayName)
            {
                string qualified = WeaponClassRegistry.QualifyKey(layer.ModId, rawKey);
                if (string.IsNullOrEmpty(qualified)) return;
                if (seen.Add(qualified))
                {
                    classes.Add(qualified);
                }
                if (!string.IsNullOrWhiteSpace(displayName))
                {
                    _weaponClassDisplayNames[qualified] = displayName.Trim();
                }
            }

            string weaponClassesDir = Path.Combine(layer.RootPath, "YAML", "WeaponClasses");
            string[] classFiles = _fs.GetFiles(weaponClassesDir, "*.yaml", recursive: true);
            Array.Sort(classFiles, StringComparer.Ordinal);
            for (int i = 0; i < classFiles.Length; i++)
            {
                try
                {
                    string rawYaml = _fs.ReadAllText(classFiles[i]);
                    WeaponClassData data = _store.Deserialize<WeaponClassData>(rawYaml);
                    if (data == null) continue;

                    if (!string.IsNullOrWhiteSpace(data.weaponClassId))
                    {
                        AddClass(data.weaponClassId, data.displayName);
                    }
                    if (data.weaponClasses != null)
                    {
                        for (int j = 0; j < data.weaponClasses.Count; j++)
                        {
                            AddClass(data.weaponClasses[j], null);
                        }
                    }
                    if (data.entries != null)
                    {
                        for (int j = 0; j < data.entries.Count; j++)
                        {
                            WeaponClassEntryData entry = data.entries[j];
                            if (entry != null)
                            {
                                AddClass(entry.weaponClassId, entry.displayName);
                            }
                        }
                    }
                }
                catch
                {
                    // 개별 YAML 오류는 무시하고 가능한 무기군 목록만 수집
                }
            }

            string starterKitsDir = Path.Combine(layer.RootPath, "YAML", "StarterKits");
            string[] kitFiles = _fs.GetFiles(starterKitsDir, "*.yaml", recursive: true);
            Array.Sort(kitFiles, StringComparer.Ordinal);
            for (int i = 0; i < kitFiles.Length; i++)
            {
                try
                {
                    string rawYaml = _fs.ReadAllText(kitFiles[i]);
                    StarterKitData kit = _store.Deserialize<StarterKitData>(rawYaml);
                    if (kit != null && !string.IsNullOrWhiteSpace(kit.weaponClass))
                    {
                        string raw = kit.weaponClass.Trim();
                        bool isKnownCore = _weaponClassesByMod.TryGetValue(CoreModId, out var coreClasses) &&
                                           coreClasses != null &&
                                           coreClasses.Exists(c => string.Equals(c, raw, StringComparison.OrdinalIgnoreCase));
                        string resolved = isKnownCore ? raw : WeaponClassRegistry.QualifyKey(layer.ModId, raw);
                        if (!string.IsNullOrEmpty(resolved) && seen.Add(resolved))
                        {
                            classes.Add(resolved);
                        }
                    }
                }
                catch
                {
                    // 개별 YAML 오류는 무시
                }
            }

            return classes;
        }

        private void LoadDomainRecords<T>(
            ModLayerInfo layer,
            string relativeDir,
            Dictionary<string, Dictionary<string, ModRecord<T>>> targetByMod,
            Func<T, string> idSelector) where T : class
        {
            var dict = GetOrCreateDict(targetByMod, layer.ModId);
            string fullDir = Path.Combine(layer.RootPath, relativeDir);
            string[] files = _fs.GetFiles(fullDir, "*.yaml", recursive: true);

            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                try
                {
                    string rawYaml = _fs.ReadAllText(file);
                    T data = _store.Deserialize<T>(rawYaml);
                    if (data == null) continue;

                    string id = idSelector(data);
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        id = Path.GetFileNameWithoutExtension(file);
                    }

                    string snapshotYaml = _store.Serialize(data);
                    DateTime writeTime = _fs.GetLastWriteTimeUtc(file);
                    dict[id] = new ModRecord<T>(id, layer.ModId, file, data, snapshotYaml, writeTime);
                }
                catch (Exception ex)
                {
                    _loadErrors.Add($"[{layer.ModId}] YAML 로드 실패 ({file}): {ex.Message}");
                }
            }
        }

        private HashSet<string> CollectBaseNames(string dir, string pattern)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] files = _fs.GetFiles(dir, pattern, recursive: true);
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileNameWithoutExtension(files[i]);
                if (!string.IsNullOrEmpty(name))
                {
                    set.Add(name);
                }
            }
            return set;
        }

        private Dictionary<string, string> LoadLocalizationKeys(ModLayerInfo layer)
        {
            var keys = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] locDirs =
            {
                Path.Combine(layer.RootPath, "YAML", "Localization"),
                Path.Combine(layer.RootPath, "Localization")
            };

            for (int d = 0; d < locDirs.Length; d++)
            {
                string[] files = _fs.GetFiles(locDirs[d], "*.yaml", recursive: true);
                for (int i = 0; i < files.Length; i++)
                {
                    string file = files[i];
                    string sourceLabel = $"{layer.ModId}/{Path.GetFileName(file)}";
                    try
                    {
                        string yaml = _fs.ReadAllText(file);
                        var parsed = _store.Deserialize<Dictionary<string, string>>(yaml);
                        if (parsed == null) continue;

                        foreach (var kvp in parsed)
                        {
                            if (!string.IsNullOrEmpty(kvp.Key) && kvp.Value != null)
                            {
                                keys[kvp.Key] = sourceLabel;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _loadErrors.Add($"[{layer.ModId}] 다국어 YAML 로드 실패 ({file}): {ex.Message}");
                    }
                }
            }

            return keys;
        }

        private void RefreshEnemyReferencedCardIds()
        {
            _enemyReferencedCardIds.Clear();

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                string[] dirs =
                {
                    Path.Combine(layer.RootPath, "Scripts", "Enemies"),
                    Path.Combine(layer.RootPath, "Scripts", "NPCs")
                };

                for (int d = 0; d < dirs.Length; d++)
                {
                    string[] luaFiles = _fs.GetFiles(dirs[d], "*.lua", recursive: true);
                    for (int f = 0; f < luaFiles.Length; f++)
                    {
                        string text = _fs.ReadAllText(luaFiles[f]);
                        MatchCollection matches = QuotedStringRegex.Matches(text);
                        for (int m = 0; m < matches.Count; m++)
                        {
                            string literal = matches[m].Groups[1].Success
                                ? matches[m].Groups[1].Value
                                : matches[m].Groups[2].Value;
                            if (!string.IsNullOrEmpty(literal))
                            {
                                _enemyReferencedCardIds.Add(literal);
                            }
                        }
                    }
                }
            }
        }

        private void RefreshAllOverrideMetadata()
        {
            Dictionary<string, string> locSources = GetMergedLocalizationSourcesUpToMod(ActiveModId);
            RefreshDomainOverrideMetadata(_cardsByMod, locSources);
            RefreshDomainOverrideMetadata(_unitsByMod, locSources);
            RefreshDomainOverrideMetadata(_dialoguesByMod, locSources);
            RefreshDomainOverrideMetadata(_narrativeFlagsByMod, locSources);
            RefreshDomainOverrideMetadata(_dialogueRoutesByMod, locSources);
        }

        private void RefreshDomainOverrideMetadata<T>(
            Dictionary<string, Dictionary<string, ModRecord<T>>> recordsByMod,
            Dictionary<string, string> locSources) where T : class
        {
            var definedMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < _layers.Count; i++)
            {
                string modId = _layers[i].ModId;
                if (!recordsByMod.TryGetValue(modId, out var dict)) continue;

                foreach (string id in dict.Keys)
                {
                    if (!definedMap.TryGetValue(id, out List<string> list))
                    {
                        list = new List<string>();
                        definedMap[id] = list;
                    }
                    list.Add(modId);
                }
            }

            for (int i = 0; i < _layers.Count; i++)
            {
                string modId = _layers[i].ModId;
                if (!recordsByMod.TryGetValue(modId, out var dict)) continue;

                int myOrder = _layers[i].OrderIndex;
                foreach (var kvp in dict)
                {
                    ModRecord<T> rec = kvp.Value;
                    List<string> defined = definedMap[kvp.Key];
                    string latestMod = defined[defined.Count - 1];
                    int latestOrder = _layerMap[latestMod].OrderIndex;

                    bool hasHigher = !string.Equals(latestMod, modId, StringComparison.Ordinal) && latestOrder > myOrder;
                    bool hasLower = defined.Any(m => _layerMap[m].OrderIndex < myOrder);

                    ModOverrideMetadata meta = rec.OverrideMetadata ?? new ModOverrideMetadata();
                    meta.DefinedInMods.Clear();
                    meta.DefinedInMods.AddRange(defined);
                    meta.EffectiveMod = latestMod;
                    meta.ShadowedByMod = hasHigher ? latestMod : string.Empty;
                    meta.IsOverridden = hasHigher || hasLower;

                    if (hasHigher)
                    {
                        meta.State = ModOverrideState.Shadowed;
                    }
                    else if (hasLower)
                    {
                        meta.State = ModOverrideState.Override;
                    }
                    else if (string.Equals(modId, CoreModId, StringComparison.Ordinal))
                    {
                        meta.State = ModOverrideState.Core;
                    }
                    else
                    {
                        meta.State = ModOverrideState.ModOnly;
                    }

                    string nameKey = $"{rec.Id}.name";
                    string descKey = $"{rec.Id}.desc";
                    meta.HasLocalizedNameKey = locSources.TryGetValue(nameKey, out string nameSource);
                    meta.LocalizedNameSource = meta.HasLocalizedNameKey ? nameSource : string.Empty;
                    meta.HasLocalizedDescKey = locSources.TryGetValue(descKey, out string descSource);
                    meta.LocalizedDescSource = meta.HasLocalizedDescKey ? descSource : string.Empty;

                    rec.OverrideMetadata = meta;
                }
            }
        }

        private List<ModRecord<T>> GetEffectiveRecords<T>(
            Dictionary<string, Dictionary<string, ModRecord<T>>> recordsByMod,
            bool includeInheritedLowerLayers) where T : class
        {
            ModLayerInfo active = ActiveLayer;
            if (active == null) return new List<ModRecord<T>>();

            var result = new Dictionary<string, ModRecord<T>>(StringComparer.Ordinal);
            if (includeInheritedLowerLayers)
            {
                for (int i = 0; i < _layers.Count; i++)
                {
                    ModLayerInfo layer = _layers[i];
                    if (layer.OrderIndex > active.OrderIndex) break;
                    if (!recordsByMod.TryGetValue(layer.ModId, out var dict)) continue;

                    foreach (var kvp in dict)
                    {
                        kvp.Value.IsReadOnlyFromLowerLayer = layer.OrderIndex < active.OrderIndex;
                        result[kvp.Key] = kvp.Value;
                    }
                }
            }
            else
            {
                if (recordsByMod.TryGetValue(active.ModId, out var dict))
                {
                    foreach (var kvp in dict)
                    {
                        kvp.Value.IsReadOnlyFromLowerLayer = false;
                        result[kvp.Key] = kvp.Value;
                    }
                }
            }

            return result.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        }

        private HashSet<string> GetMergedStringSet(
            Dictionary<string, HashSet<string>> byMod,
            string upToModId,
            StringComparer comparer)
        {
            ModLayerInfo target = GetLayer(upToModId);
            int maxOrder = target != null ? target.OrderIndex : int.MaxValue;
            var merged = new HashSet<string>(comparer);

            for (int i = 0; i < _layers.Count; i++)
            {
                ModLayerInfo layer = _layers[i];
                if (layer.OrderIndex > maxOrder) break;

                if (byMod.TryGetValue(layer.ModId, out var set))
                {
                    foreach (string item in set)
                    {
                        merged.Add(item);
                    }
                }
            }

            return merged;
        }

        private void DeleteRecordInternal<T>(
            Dictionary<string, Dictionary<string, ModRecord<T>>> recordsByMod,
            ModRecord<T> record) where T : class
        {
            if (recordsByMod.TryGetValue(record.ModId, out var dict))
            {
                dict.Remove(record.Id);
            }

            if (!record.IsNewUnsaved && !string.IsNullOrEmpty(record.FilePath))
            {
                _fs.DeleteFile(record.FilePath);
            }
        }

        private static Dictionary<string, ModRecord<T>> GetOrCreateDict<T>(
            Dictionary<string, Dictionary<string, ModRecord<T>>> map,
            string modId) where T : class
        {
            if (!map.TryGetValue(modId, out var dict))
            {
                dict = new Dictionary<string, ModRecord<T>>(StringComparer.Ordinal);
                map[modId] = dict;
            }
            return dict;
        }
    }

    /// <summary>
    /// 인라인 Lua 편집기의 파일 경로별 미저장 드래프트 엔트리입니다.
    /// 탭/항목 전환·인스펙터 리빌드·검증 라인 점프 시에도 편집 중인 Lua 버퍼를 보존하고
    /// 전체 저장(Ctrl+S) 전 일괄 정적 린트 검증에 사용합니다.
    /// </summary>
    public sealed class ModLuaDraftEntry
    {
        public string FilePath { get; }
        public string Text { get; set; }
        public DateTime LoadedWriteTimeUtc { get; set; }
        public object LintContext { get; set; }

        public ModLuaDraftEntry(string filePath, string text, DateTime loadedWriteTimeUtc, object lintContext)
        {
            FilePath = filePath ?? string.Empty;
            Text = text ?? string.Empty;
            LoadedWriteTimeUtc = loadedWriteTimeUtc;
            LintContext = lintContext;
        }
    }

    /// <summary>
    /// 워크스페이스 단위로 인라인 Lua 미저장 드래프트를 관리하는 저장소입니다.
    /// </summary>
    public sealed class ModLuaDraftStore
    {
        private readonly Dictionary<string, ModLuaDraftEntry> _drafts =
            new Dictionary<string, ModLuaDraftEntry>(StringComparer.OrdinalIgnoreCase);

        public bool HasAnyDrafts => _drafts.Count > 0;
        public int Count => _drafts.Count;

        public void SetDraft(string filePath, string text, DateTime loadedWriteTimeUtc, object lintContext)
        {
            string key = NormalizeKey(filePath);
            if (string.IsNullOrEmpty(key)) return;

            if (_drafts.TryGetValue(key, out ModLuaDraftEntry existing))
            {
                existing.Text = text ?? string.Empty;
                if (lintContext != null) existing.LintContext = lintContext;
            }
            else
            {
                _drafts[key] = new ModLuaDraftEntry(filePath, text, loadedWriteTimeUtc, lintContext);
            }
        }

        public bool TryGetEntry(string filePath, out ModLuaDraftEntry entry)
        {
            entry = null;
            string key = NormalizeKey(filePath);
            return !string.IsNullOrEmpty(key) && _drafts.TryGetValue(key, out entry);
        }

        public bool TryGetDraft(string filePath, out string text)
        {
            text = null;
            if (TryGetEntry(filePath, out ModLuaDraftEntry entry) && entry != null)
            {
                text = entry.Text;
                return true;
            }
            return false;
        }

        public bool RemoveDraft(string filePath)
        {
            string key = NormalizeKey(filePath);
            return !string.IsNullOrEmpty(key) && _drafts.Remove(key);
        }

        public List<ModLuaDraftEntry> GetAllDrafts()
        {
            return new List<ModLuaDraftEntry>(_drafts.Values);
        }

        public void Clear()
        {
            _drafts.Clear();
        }

        private static string NormalizeKey(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return string.Empty;
            try
            {
                return Path.GetFullPath(filePath);
            }
            catch
            {
                return filePath.Trim();
            }
        }
    }
}
