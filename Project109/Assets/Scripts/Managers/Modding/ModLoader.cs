using System;
using System.Collections.Generic;
using System.IO;
using EventStructs;
using GameItem.Types;
using UnityEngine;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

public class ModLoader
{
    // 로딩된 데이터를 보관할 글로벌 딕셔너리
    // Key: effectName (고유 ID), Value: EffectData
    public Dictionary<string, EffectData> EffectDatabase { get; private set; } = new Dictionary<string, EffectData>();

    // Key: relicName (고유 ID), Value: RelicData
    public Dictionary<string, RelicData> RelicDatabase { get; private set; } = new Dictionary<string, RelicData>();

    // Key: cardName (고유 ID), Value: CardData
    public Dictionary<string, CardData> CardDatabase { get; private set; } = new Dictionary<string, CardData>();

    // Key: upgradeId (고유 ID), Value: CardUpgradeOptionData (일반·희귀 공용 강화 풀)
    public Dictionary<string, CardUpgradeOptionData> CardUpgradeDatabase { get; private set; } = new Dictionary<string, CardUpgradeOptionData>();

    // 카드 강화 수행처(forge/altar 등)별 선택지 수 및 등급 가중치 테이블
    public CardUpgradeRateTableData CardUpgradeRateTable { get; private set; } = CardUpgradeRateTableData.CreateDefault();

    // Key: loadoutId (고유 ID), Value: StarterKitData
    public Dictionary<string, StarterKitData> StarterKitDatabase { get; private set; } = new Dictionary<string, StarterKitData>();

    // Key: unitId (고유 ID), Value: NPCUnitData
    public Dictionary<string, NPCUnitData> NPCUnitDatabase { get; private set; } = new Dictionary<string, NPCUnitData>();

    // Key: battleId 또는 dataPath (고유 ID), Value: BattleData
    public Dictionary<string, BattleData> BattleDatabase { get; private set; } = new Dictionary<string, BattleData>();

    // Key: dialogueID (고유 ID), Value: DialogueData
    public Dictionary<string, DialogueData> DialogueDatabase { get; private set; } = new Dictionary<string, DialogueData>();

    // Key: interactableID (고유 ID), Value: InteractableData
    public Dictionary<string, InteractableData> InteractableDatabase { get; private set; } = new Dictionary<string, InteractableData>();

    // Key: dropTableID (고유 ID), Value: DropTableData
    public Dictionary<string, DropTableData> DropTableDatabase { get; private set; } = new Dictionary<string, DropTableData>();

    // Key: keywordId (고유 ID), Value: KeywordData (전투 행동 키워드 툴팁 데이터)
    public Dictionary<string, KeywordData> KeywordDatabase { get; private set; } = new Dictionary<string, KeywordData>();

    // Key: flagId (고유 ID), Value: NarrativeFlagData (저장형 서사 플래그 메타데이터)
    public Dictionary<string, NarrativeFlagData> NarrativeFlagDatabase { get; private set; } = new Dictionary<string, NarrativeFlagData>();

    // Key: routeId (고유 ID), Value: DialogueRouteData (하데스식 대화 라우터 엔트리)
    public Dictionary<string, DialogueRouteData> DialogueRouteDatabase { get; private set; } = new Dictionary<string, DialogueRouteData>();

    private static readonly IDeserializer _yamlDeserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    private int _starterKitLoadOrder;
    private int _currentModLoadOrder;
    private readonly List<string> _loadedModIds = new List<string>();

    /// <summary>
    /// 현재 로드 완료된 모드 ID 목록입니다. ("Core" 최우선 + 유저 모드 폴더명 알파벳 오름차순)
    /// </summary>
    public IReadOnlyList<string> LoadedModIds => _loadedModIds;

    private static ModLoader _instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        CompendiumCatalogService.InvalidateCache();
        if (_instance != null)
        {
            ModLoader previous = _instance;
            _instance = null;
            LuaManager.OnBeforeLuaEnvDispose -= previous.DisposeLuaResources;
            previous.DisposeLuaResources();
            previous.ClearRuntimeIconReferences();
        }
        ModAssetLoader.ReleaseRuntimeIcons();
    }

    public static ModLoader Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = new ModLoader();
            }
            return _instance;
        }
    }

    private ModLoader()
    {
        LuaManager.OnBeforeLuaEnvDispose -= DisposeLuaResources;
        LuaManager.OnBeforeLuaEnvDispose += DisposeLuaResources;
    }

    /// <summary>
    /// 정적 모드 데이터베이스(ModObjectFactory 미리보기 캐시 및 각 스키마의 luaPrototype)가 보유한 모든 Lua 참조를 일괄 해제합니다.
    /// </summary>
    public void DisposeLuaResources()
    {
        ModObjectFactory.DisposeCachedDescriptions();
        bool canDisposeLua = LuaManager.IsLuaEnvAlive;

        foreach (CardData data in CardDatabase.Values)
        {
            data?.DisposeLuaResources(canDisposeLua);
        }
        foreach (RelicData data in RelicDatabase.Values)
        {
            data?.DisposeLuaResources(canDisposeLua);
        }
        foreach (EffectData data in EffectDatabase.Values)
        {
            data?.DisposeLuaResources(canDisposeLua);
        }
        foreach (NPCUnitData data in NPCUnitDatabase.Values)
        {
            data?.DisposeLuaResources(canDisposeLua);
        }
    }

    /// <summary>
    /// 모드 스키마에 연결된 런타임 아이콘 스프라이트 참조를 비웁니다.
    /// </summary>
    private void ClearRuntimeIconReferences()
    {
        foreach (CardData data in CardDatabase.Values)
        {
            if (data != null) data.cardSprite = null;
        }
        foreach (RelicData data in RelicDatabase.Values)
        {
            if (data != null) data.iconSprite = null;
        }
        foreach (EffectData data in EffectDatabase.Values)
        {
            if (data != null) data.iconSprite = null;
        }
        foreach (StarterKitData data in StarterKitDatabase.Values)
        {
            data?.ClearRuntimeSpriteReference();
        }
    }

    public void LoadAllMods()
    {
        // PlayMode 재진입 또는 핫 리로드 시 LuaManager 종료 훅 구독을 보장하고 기존 도감·Lua·아이콘 리소스를 선제 해제
        LuaManager.OnBeforeLuaEnvDispose -= DisposeLuaResources;
        LuaManager.OnBeforeLuaEnvDispose += DisposeLuaResources;
        CompendiumCatalogService.InvalidateCache();
        DisposeLuaResources();
        ClearRuntimeIconReferences();
        ModAssetLoader.ReleaseRuntimeIcons();

        EffectDatabase.Clear();
        RelicDatabase.Clear();
        CardDatabase.Clear();
        CardUpgradeDatabase.Clear();
        CardUpgradeRateTable = CardUpgradeRateTableData.CreateDefault();
        StarterKitDatabase.Clear();
        NPCUnitDatabase.Clear();
        BattleDatabase.Clear();
        DialogueDatabase.Clear();
        InteractableDatabase.Clear();
        DropTableDatabase.Clear();
        KeywordDatabase.Clear();
        NarrativeFlagDatabase.Clear();
        DialogueRouteDatabase.Clear();
        LocalizationManager.Clear();
        DamageTypeRegistry.Reset();
        WeaponClassRegistry.Reset();
        WeaponClassRegistry.SetLocalizationResolver(LocalizationManager.GetOrDefault);
        LocationTypeRegistry.Reset();
        LocationTypeRegistry.SetLocalizationResolver(LocalizationManager.GetOrDefault);
        StatTargetRegistry.Reset();
        StatTargetRegistry.SetLocalizationResolver(LocalizationManager.GetOrDefault);
        CombatVFXPresetRegistry.Reset();
        _loadedModIds.Clear();
        _currentModLoadOrder = 0;

        // 1. 바닐라(Core) 모드 로딩
        // 경로: Assets/StreamingAssets/Mods/Core
        string coreModPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core");
        _starterKitLoadOrder = 0;
        if (Directory.Exists(coreModPath))
        {
            LoadModDirectory(coreModPath, true);
            _loadedModIds.Add("Core");
        }

        // 2. 유저 모드 로딩 (폴더명 StringComparer.Ordinal 알파벳 오름차순, 동일 ID 후순위 덮어쓰기)
        // 경로: C:/Users/.../AppData/LocalLow/Company/Project109/mods
        string userModsPath = Path.Combine(Application.persistentDataPath, "mods");
        if (Directory.Exists(userModsPath))
        {
            LoadUserModsFromRoot(userModsPath);
        }
        else
        {
            // 유저 모드 폴더가 없으면 자동 생성
            Directory.CreateDirectory(userModsPath);
        }

        if (GameItemRewardManager.instance != null)
        {
            GameItemRewardManager.instance.InitializeDatabases(CardDatabase, RelicDatabase, DropTableDatabase);
        }

        Debug.Log($"[ModLoader] 총 {EffectDatabase.Count}개의 이펙트 데이터, {RelicDatabase.Count}개의 유물 데이터, {CardDatabase.Count}개의 카드 데이터, {CardUpgradeDatabase.Count}개의 공용 강화 모듈 데이터, {StarterKitDatabase.Count}개의 시작 키트 데이터, {NPCUnitDatabase.Count}개의 적 데이터, {BattleDatabase.Count}개의 전투 데이터, {InteractableDatabase.Count}개의 상호작용 데이터, {DropTableDatabase.Count}개의 드롭 테이블 데이터, {KeywordDatabase.Count}개의 키워드 데이터가 로드되었습니다.");
    }

    /// <summary>
    /// 지정한 유저 모드 루트 하위 폴더를 폴더명 기준 StringComparer.Ordinal 오름차순으로 정렬하여 반환합니다.
    /// </summary>
    public static string[] GetSortedUserModDirectories(string userModsRoot)
    {
        if (string.IsNullOrEmpty(userModsRoot) || !Directory.Exists(userModsRoot))
        {
            return Array.Empty<string>();
        }

        string[] userModDirs = Directory.GetDirectories(userModsRoot);
        Array.Sort(userModDirs, (left, right) =>
            StringComparer.Ordinal.Compare(Path.GetFileName(left), Path.GetFileName(right)));
        return userModDirs;
    }

    /// <summary>
    /// 지정한 유저 모드 루트 디렉터리의 하위 모드들을 알파벳 오름차순(StringComparer.Ordinal)으로 순차 적재합니다.
    /// </summary>
    public void LoadUserModsFromRoot(string userModsRoot)
    {
        string[] sortedUserModDirs = GetSortedUserModDirectories(userModsRoot);
        if (sortedUserModDirs.Length > 0)
        {
            CompendiumCatalogService.InvalidateCache();
        }
        for (int i = 0; i < sortedUserModDirs.Length; i++)
        {
            string modDir = sortedUserModDirs[i];
            LoadModDirectory(modDir, false);
            string modId = Path.GetFileName(modDir);
            if (!string.IsNullOrEmpty(modId) && !_loadedModIds.Contains(modId))
            {
                _loadedModIds.Add(modId);
            }
        }
    }

    private static void DisposeSingleSchemaLuaResources(object schemaData)
    {
        bool canDisposeLua = LuaManager.IsLuaEnvAlive;
        if (schemaData is CardData cardData)
        {
            ModObjectFactory.DisposeCachedCardDescription(cardData);
            cardData.DisposeLuaResources(canDisposeLua);
        }
        else if (schemaData is RelicData relicData)
        {
            relicData.DisposeLuaResources(canDisposeLua);
        }
        else if (schemaData is EffectData effectData)
        {
            effectData.DisposeLuaResources(canDisposeLua);
        }
        else if (schemaData is NPCUnitData npcUnitData)
        {
            npcUnitData.DisposeLuaResources(canDisposeLua);
        }
    }

    private void LoadModDirectory(string modDir, bool isCoreMod = false)
    {
        if (!Directory.Exists(modDir)) return;

        Debug.Log($"[ModLoader] 모드 폴더 탐색 중: {modDir}");

        // [피해 유형(DamageTypes) 레지스트리 등록]
        // Core -> 유저 모드 오름차순으로 YAML/DamageTypes/*.yaml을 결정론적 등록합니다.
        string modId = isCoreMod ? DamageTypeRegistry.CoreModId : Path.GetFileName(modDir);
        string damageTypesPath = Path.Combine(modDir, "YAML", "DamageTypes");
        if (Directory.Exists(damageTypesPath))
        {
            LoadDamageTypesFromPath(damageTypesPath, modId);
        }

        // [무기군(WeaponClasses) 레지스트리 등록]
        // Core -> 유저 모드 오름차순으로 YAML/WeaponClasses/*.yaml을 결정론적 등록합니다.
        string weaponClassesPath = Path.Combine(modDir, "YAML", "WeaponClasses");
        if (Directory.Exists(weaponClassesPath))
        {
            LoadWeaponClassesFromPath(weaponClassesPath, modId);
        }

        // [지역(Locations) 레지스트리 등록]
        // Core -> 유저 모드 오름차순으로 YAML/Locations/*.yaml을 결정론적 등록합니다.
        string locationsPath = Path.Combine(modDir, "YAML", "Locations");
        if (Directory.Exists(locationsPath))
        {
            LoadLocationsFromPath(locationsPath, modId);
        }

        // [스탯 대상(Stats) 레지스트리 등록]
        // Core -> 유저 모드 오름차순으로 YAML/Stats/*.yaml을 결정론적 등록합니다.
        string statsPath = Path.Combine(modDir, "YAML", "Stats");
        if (Directory.Exists(statsPath))
        {
            LoadStatTargetsFromPath(statsPath, modId);
        }

        // [전투 VFX 프리셋(VFXPresets) 레지스트리 등록]
        // Core -> 유저 모드 오름차순으로 YAML/VFXPresets/*.yaml을 결정론적 등록합니다.
        string vfxPresetsPath = Path.Combine(modDir, "YAML", "VFXPresets");
        if (Directory.Exists(vfxPresetsPath))
        {
            LoadVFXPresetsFromPath(vfxPresetsPath, modId);
        }

        // [루아 스크립트 경로 등록]
        // 모드가 가진 Scripts 폴더를 LuaManager에 검색 경로로 등록합니다.
        // (LuaManager는 내부적으로 하위 폴더(Scripts/Effects, Scripts/Relics 등)를 모두 자동 탐색합니다)
        string scriptsPath = Path.Combine(modDir, "Scripts");
        if (Directory.Exists(scriptsPath) && LuaManager.Instance != null)
        {
            LuaManager.Instance.AddSearchPath(scriptsPath);
        }

        // [카드 태그(CardTag) 로딩]
        // 모드 폴더 하위의 "Scripts/CardTags" 폴더 내 모든 루아 스크립트를 사전 컴파일 및 등록합니다.
        string cardTagsPath = Path.Combine(modDir, "Scripts", "CardTags");
        if (Directory.Exists(cardTagsPath))
        {
            LoadCardTagsFromPath(cardTagsPath);
        }

        // [유닛 태그(UnitTag) 로딩]
        // 모드 폴더 하위의 "Scripts/UnitTags" 폴더 내 모든 루아 스크립트를 사전 컴파일 및 등록합니다.
        string unitTagsPath = Path.Combine(modDir, "Scripts", "UnitTags");
        if (Directory.Exists(unitTagsPath))
        {
            LoadUnitTagsFromPath(unitTagsPath);
        }

        // [다이얼로그 선택지(Choice) 로딩]
        // 유저 모드 호환용 구형("Scripts/Choice")과 표준("Scripts/Choices") 폴더를 순서대로 사전 컴파일·캐싱합니다.
        string legacyChoicesPath = Path.Combine(modDir, "Scripts", "Choice");
        if (Directory.Exists(legacyChoicesPath))
        {
            LoadChoicesFromPath(legacyChoicesPath);
        }

        string choicesPath = Path.Combine(modDir, "Scripts", "Choices");
        if (Directory.Exists(choicesPath))
        {
            LoadChoicesFromPath(choicesPath);
        }

        // [대화 라우터 Predicate(Scripts/Predicates) 로딩]
        string predicatesPath = Path.Combine(modDir, "Scripts", "Predicates");
        if (Directory.Exists(predicatesPath))
        {
            LoadPredicatesFromPath(predicatesPath);
        }

        // [시작 키트(StarterKit) 선행 로딩 — 미선언 유저 모드 무기군 자동 등록 및 키 정규화]
        string starterKitsPath = Path.Combine(modDir, "YAML", "StarterKits");
        if (Directory.Exists(starterKitsPath))
        {
            LoadDataFromPath(starterKitsPath, modDir, StarterKitDatabase, d => d.loadoutId, "시작 키트", kit =>
            {
                kit.isCoreMod = isCoreMod;
                kit.loadOrder = _starterKitLoadOrder++;
                kit.weaponClass = ResolveAndRegisterStarterKitWeaponClass(modId, kit.weaponClass);
                kit.characterStat?.SyncFromYamlCustomStats(modId, registerMissing: true);
            });
        }

        // [이펙트(Effect) 로딩]
        string effectsPath = Path.Combine(modDir, "YAML", "Effects");
        if (Directory.Exists(effectsPath))
        {
            LoadDataFromPath(effectsPath, modDir, EffectDatabase, d => d.effectName, "이펙트");
        }

        // [유물(Relic) 로딩]
        string relicsPath = Path.Combine(modDir, "YAML", "Relics");
        if (Directory.Exists(relicsPath))
        {
            LoadDataFromPath(relicsPath, modDir, RelicDatabase, d => d.relicName, "유물", relic =>
            {
                NormalizeWeaponClassListForMod(relic.weaponClasses, modId);
            });
        }

        // [카드(Card) 로딩]
        string cardsPath = Path.Combine(modDir, "YAML", "Cards");
        if (Directory.Exists(cardsPath))
        {
            LoadDataFromPath(cardsPath, modDir, CardDatabase, d => d.cardName, "카드", card =>
            {
                NormalizeWeaponClassListForMod(card.weaponClasses, modId);
                if (card.specialUpgrades != null)
                {
                    for (int i = 0; i < card.specialUpgrades.Count; i++)
                    {
                        if (card.specialUpgrades[i] != null)
                        {
                            NormalizeWeaponClassListForMod(card.specialUpgrades[i].allowedWeaponClasses, modId);
                        }
                    }
                }
            });
        }

        // [공용 카드 강화 풀(CardUpgrades) 로딩]
        string cardUpgradesPath = Path.Combine(modDir, "YAML", "CardUpgrades");
        if (Directory.Exists(cardUpgradesPath))
        {
            LoadDataFromPath(cardUpgradesPath, modDir, CardUpgradeDatabase, d => d.upgradeId, "카드 강화", upgrade =>
            {
                NormalizeWeaponClassListForMod(upgrade.allowedWeaponClasses, modId);
            });
        }

        // [카드 강화 등급 확률 밸런스 테이블(Balance/card_upgrade_rates.yaml) 로딩 — 프로필 키 단위 오버라이드]
        string balancePath = Path.Combine(modDir, "YAML", "Balance");
        if (Directory.Exists(balancePath))
        {
            LoadCardUpgradeRatesFromPath(balancePath);
        }

        // [적군 AI(Enemy) 로딩]
        string enemiesPath = Path.Combine(modDir, "YAML", "Enemies");
        if (Directory.Exists(enemiesPath))
        {
            LoadDataFromPath(enemiesPath, modDir, NPCUnitDatabase, d => d.unitId, "적", npc =>
            {
                npc.characterStat?.SyncFromYamlCustomStats(modId, registerMissing: true);
            });
        }

        // [전투(Battle) 로딩]
        string battlesPath = Path.Combine(modDir, "YAML", "Battles");
        if (Directory.Exists(battlesPath))
        {
            LoadDataFromPath(battlesPath, modDir, BattleDatabase, d => d.ID, "전투", battle =>
            {
                if (!string.IsNullOrWhiteSpace(battle.battleLocation))
                {
                    battle.battleLocation = LocationTypeRegistry.ResolveKeyForMod(modId, battle.battleLocation);
                }
            });
        }

        // [다이얼로그(Dialogue) 로딩]
        string dialoguesPath = Path.Combine(modDir, "YAML", "Dialogues");
        if (Directory.Exists(dialoguesPath))
        {
            LoadDataFromPath(dialoguesPath, modDir, DialogueDatabase, d => d.dialogueID, "다이얼로그");
        }

        // [상호작용(Interactable) 로딩]
        string interactablesPath = Path.Combine(modDir, "YAML", "Interactables");
        if (Directory.Exists(interactablesPath))
        {
            LoadDataFromPath(interactablesPath, modDir, InteractableDatabase, d => d.interactableID, "상호작용");
        }

        // [드롭 테이블(DropTable) 로딩]
        string dropTablesPath = Path.Combine(modDir, "YAML", "DropTables");
        if (Directory.Exists(dropTablesPath))
        {
            LoadDataFromPath(dropTablesPath, modDir, DropTableDatabase, d => d.dropTableID, "드롭 테이블", dropTable =>
            {
                NormalizeWeaponClassListForMod(dropTable.allowedWeaponClasses, modId);
            });
        }

        // [전투 행동 키워드(Keyword) 로딩]
        string keywordsPath = Path.Combine(modDir, "YAML", "Keywords");
        if (Directory.Exists(keywordsPath))
        {
            LoadDataFromPath(keywordsPath, modDir, KeywordDatabase, d => d.keywordId, "키워드");
        }

        // [서사 진행도 플래그(NarrativeFlags) 로딩]
        string narrativeFlagsPath = Path.Combine(modDir, "YAML", "NarrativeFlags");
        if (Directory.Exists(narrativeFlagsPath))
        {
            LoadDataFromPath(narrativeFlagsPath, modDir, NarrativeFlagDatabase, d => d.flagId, "서사 플래그");
        }

        // [대화 라우트(DialogueRoutes) 로딩 — 동률 시 후순위 모드 우선을 위해 modLoadOrder/sourceModId 기록]
        int routeModOrder = _currentModLoadOrder++;
        string dialogueRoutesPath = Path.Combine(modDir, "YAML", "DialogueRoutes");
        if (Directory.Exists(dialogueRoutesPath))
        {
            LoadDataFromPath(dialogueRoutesPath, modDir, DialogueRouteDatabase, d => d.routeId, "대화 라우트", route =>
            {
                route.modLoadOrder = routeModOrder;
                route.sourceModId = modId;
            });
        }
        LocalizationManager.LoadFromModDirectory(modDir);
    }

    private void LoadDataFromPath<T>(string dataPath, string modRootPath, Dictionary<string, T> targetDict, System.Func<T, string> keySelector, string typeName, System.Action<T> onLoaded = null) where T : class
    {
        var deserializer = _yamlDeserializer;
        XLua.LuaEnv luaEnv = LuaManager.Instance != null ? LuaManager.Instance.luaEnv : null;

        string[] yamlFiles = Directory.GetFiles(dataPath, "*.yaml", SearchOption.AllDirectories);
        Array.Sort(yamlFiles, StringComparer.Ordinal);

        foreach (string file in yamlFiles)
        {
            string yamlContent = File.ReadAllText(file);
            try
            {
                T data = deserializer.Deserialize<T>(yamlContent);
                if (data != null)
                {
                    if (data is IModAssetResolver resolver)
                    {
                        if (!resolver.ResolveAndValidate(modRootPath, luaEnv))
                        {
                            Debug.LogWarning($"[ModLoader] 무결성 검증 실패로 {typeName} 데이터가 무시되었습니다: {file}");
                            continue;
                        }
                    }

                    string key = keySelector(data);
                    if (!string.IsNullOrEmpty(key))
                    {
                        if (targetDict.TryGetValue(key, out T previous) && previous != null && !ReferenceEquals(previous, data))
                        {
                            DisposeSingleSchemaLuaResources(previous);
                        }
                        onLoaded?.Invoke(data);
                        targetDict[key] = data;
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[ModLoader] YAML 파싱 에러 ({file}):\n{e.Message}");
            }
        }
    }

    /// <summary>
    /// 지정한 YAML/DamageTypes 디렉터리에서 모든 *.yaml 파일을 알파벳 오름차순으로 읽어
    /// DamageTypeRegistry에 등록합니다.
    /// </summary>
    public static void LoadDamageTypesFromPath(string damageTypesPath, string modId)
    {
        if (string.IsNullOrEmpty(damageTypesPath) || !Directory.Exists(damageTypesPath))
        {
            return;
        }

        string[] yamlFiles = Directory.GetFiles(damageTypesPath, "*.yaml", SearchOption.AllDirectories);
        Array.Sort(yamlFiles, StringComparer.Ordinal);

        foreach (string file in yamlFiles)
        {
            try
            {
                string yamlContent = File.ReadAllText(file);
                DamageTypeData data = _yamlDeserializer.Deserialize<DamageTypeData>(yamlContent);
                if (data == null) continue;

                if (!string.IsNullOrWhiteSpace(data.damageTypeId))
                {
                    DamageTypeRegistry.RegisterForMod(modId, data.damageTypeId);
                }

                if (data.damageTypes != null)
                {
                    for (int i = 0; i < data.damageTypes.Count; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(data.damageTypes[i]))
                        {
                            DamageTypeRegistry.RegisterForMod(modId, data.damageTypes[i]);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[ModLoader] 피해 유형 YAML 파싱 에러 ({file}):\n{e.Message}");
            }
        }
    }

    /// <summary>
    /// 지정한 YAML/WeaponClasses 디렉터리에서 모든 *.yaml 파일을 알파벳 오름차순으로 읽어
    /// WeaponClassRegistry에 등록합니다.
    /// </summary>
    public static void LoadWeaponClassesFromPath(string weaponClassesPath, string modId)
    {
        if (string.IsNullOrEmpty(weaponClassesPath) || !Directory.Exists(weaponClassesPath))
        {
            return;
        }

        string[] yamlFiles = Directory.GetFiles(weaponClassesPath, "*.yaml", SearchOption.AllDirectories);
        Array.Sort(yamlFiles, StringComparer.Ordinal);

        foreach (string file in yamlFiles)
        {
            try
            {
                string yamlContent = File.ReadAllText(file);
                WeaponClassData data = _yamlDeserializer.Deserialize<WeaponClassData>(yamlContent);
                if (data == null) continue;

                if (!string.IsNullOrWhiteSpace(data.weaponClassId))
                {
                    WeaponClassRegistry.RegisterForMod(
                        modId,
                        data.weaponClassId,
                        data.displayName,
                        data.isPlayable,
                        data.sortOrder);
                }

                if (data.weaponClasses != null)
                {
                    for (int i = 0; i < data.weaponClasses.Count; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(data.weaponClasses[i]))
                        {
                            WeaponClassRegistry.RegisterForMod(modId, data.weaponClasses[i]);
                        }
                    }
                }

                if (data.entries != null)
                {
                    for (int i = 0; i < data.entries.Count; i++)
                    {
                        WeaponClassEntryData entry = data.entries[i];
                        if (entry != null && !string.IsNullOrWhiteSpace(entry.weaponClassId))
                        {
                            WeaponClassRegistry.RegisterForMod(
                                modId,
                                entry.weaponClassId,
                                entry.displayName,
                                entry.isPlayable,
                                entry.sortOrder);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[ModLoader] 무기군 YAML 파싱 에러 ({file}):\n{e.Message}");
            }
        }
    }

    /// <summary>
    /// 지정한 YAML/Locations 디렉터리에서 모든 *.yaml 파일을 알파벳 오름차순으로 읽어
    /// LocationTypeRegistry에 등록합니다.
    /// </summary>
    public static void LoadLocationsFromPath(string locationsPath, string modId)
    {
        if (string.IsNullOrEmpty(locationsPath) || !Directory.Exists(locationsPath))
        {
            return;
        }

        string[] yamlFiles = Directory.GetFiles(locationsPath, "*.yaml", SearchOption.AllDirectories);
        Array.Sort(yamlFiles, StringComparer.Ordinal);

        foreach (string file in yamlFiles)
        {
            try
            {
                string yamlContent = File.ReadAllText(file);
                LocationTypeData data = _yamlDeserializer.Deserialize<LocationTypeData>(yamlContent);
                if (data == null) continue;

                if (!string.IsNullOrWhiteSpace(data.locationId))
                {
                    LocationTypeRegistry.RegisterForMod(
                        modId,
                        data.locationId,
                        data.displayName,
                        data.sortOrder);
                }

                if (data.locations != null)
                {
                    for (int i = 0; i < data.locations.Count; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(data.locations[i]))
                        {
                            LocationTypeRegistry.RegisterForMod(modId, data.locations[i]);
                        }
                    }
                }

                if (data.entries != null)
                {
                    for (int i = 0; i < data.entries.Count; i++)
                    {
                        LocationTypeEntryData entry = data.entries[i];
                        if (entry != null && !string.IsNullOrWhiteSpace(entry.locationId))
                        {
                            LocationTypeRegistry.RegisterForMod(
                                modId,
                                entry.locationId,
                                entry.displayName,
                                entry.sortOrder);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[ModLoader] 지역 YAML 파싱 에러 ({file}):\n{e.Message}");
            }
        }
    }

    /// <summary>
    /// 지정한 YAML/Stats 디렉터리에서 모든 *.yaml 파일을 알파벳 오름차순으로 읽어
    /// StatTargetRegistry에 등록합니다.
    /// </summary>
    public static void LoadStatTargetsFromPath(string statsPath, string modId)
    {
        if (string.IsNullOrEmpty(statsPath) || !Directory.Exists(statsPath))
        {
            return;
        }

        string[] yamlFiles = Directory.GetFiles(statsPath, "*.yaml", SearchOption.AllDirectories);
        Array.Sort(yamlFiles, StringComparer.Ordinal);

        foreach (string file in yamlFiles)
        {
            try
            {
                string yamlContent = File.ReadAllText(file);
                StatTargetData data = _yamlDeserializer.Deserialize<StatTargetData>(yamlContent);
                if (data == null) continue;

                if (!string.IsNullOrWhiteSpace(data.statId))
                {
                    StatTargetRegistry.RegisterForMod(
                        modId,
                        data.statId,
                        data.displayName,
                        data.defaultValue,
                        data.minValue,
                        data.maxValue.HasValue,
                        data.maxValue ?? float.PositiveInfinity,
                        data.isInteger,
                        data.showInUI,
                        data.sortOrder);
                }

                if (data.stats != null)
                {
                    for (int i = 0; i < data.stats.Count; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(data.stats[i]))
                        {
                            StatTargetRegistry.RegisterForMod(modId, data.stats[i]);
                        }
                    }
                }

                if (data.entries != null)
                {
                    for (int i = 0; i < data.entries.Count; i++)
                    {
                        StatTargetEntryData entry = data.entries[i];
                        if (entry != null && !string.IsNullOrWhiteSpace(entry.statId))
                        {
                            StatTargetRegistry.RegisterForMod(
                                modId,
                                entry.statId,
                                entry.displayName,
                                entry.defaultValue,
                                entry.minValue,
                                entry.maxValue.HasValue,
                                entry.maxValue ?? float.PositiveInfinity,
                                entry.isInteger,
                                entry.showInUI,
                                entry.sortOrder);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[ModLoader] 스탯 대상 YAML 파싱 에러 ({file}):\n{e.Message}");
            }
        }
    }

    /// <summary>
    /// 지정한 YAML/VFXPresets 디렉터리에서 모든 *.yaml 파일을 알파벳 오름차순으로 읽어
    /// CombatVFXPresetRegistry에 등록합니다.
    /// </summary>
    public static void LoadVFXPresetsFromPath(string vfxPresetsPath, string modId)
    {
        if (string.IsNullOrEmpty(vfxPresetsPath) || !Directory.Exists(vfxPresetsPath))
        {
            return;
        }

        string[] yamlFiles = Directory.GetFiles(vfxPresetsPath, "*.yaml", SearchOption.AllDirectories);
        Array.Sort(yamlFiles, StringComparer.Ordinal);

        foreach (string file in yamlFiles)
        {
            try
            {
                string yamlContent = File.ReadAllText(file);
                CombatVFXPresetData data = _yamlDeserializer.Deserialize<CombatVFXPresetData>(yamlContent);
                if (data == null) continue;

                if (!string.IsNullOrWhiteSpace(data.presetId))
                {
                    CombatVFXPresetRegistry.RegisterForMod(
                        modId,
                        data.presetId,
                        data.defaultColor,
                        data.defaultDuration,
                        data.fallbackPreset,
                        data.useUnscaledTime);
                }

                if (data.presets != null)
                {
                    for (int i = 0; i < data.presets.Count; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(data.presets[i]))
                        {
                            CombatVFXPresetRegistry.RegisterForMod(modId, data.presets[i]);
                        }
                    }
                }

                if (data.entries != null)
                {
                    for (int i = 0; i < data.entries.Count; i++)
                    {
                        CombatVFXPresetEntryData entry = data.entries[i];
                        if (entry != null && !string.IsNullOrWhiteSpace(entry.presetId))
                        {
                            CombatVFXPresetRegistry.RegisterForMod(
                                modId,
                                entry.presetId,
                                entry.defaultColor,
                                entry.defaultDuration,
                                entry.fallbackPreset,
                                entry.useUnscaledTime);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[ModLoader] 전투 VFX 프리셋 YAML 파싱 에러 ({file}):\n{e.Message}");
            }
        }
    }

    private static string ResolveAndRegisterStarterKitWeaponClass(string modId, string rawWeaponClass)
    {
        if (string.IsNullOrWhiteSpace(rawWeaponClass))
        {
            return WeaponClassRegistry.DefaultPlayableKey;
        }

        string resolved = WeaponClassRegistry.ResolveKeyForMod(modId, rawWeaponClass);
        if (!WeaponClassRegistry.IsRegistered(resolved))
        {
            int id = WeaponClassRegistry.RegisterForMod(modId, rawWeaponClass, isPlayable: true);
            string registered = WeaponClassRegistry.GetName(id);
            if (!string.IsNullOrEmpty(registered))
            {
                return registered;
            }
        }

        return resolved;
    }

    private static void NormalizeWeaponClassListForMod(List<string> weaponClasses, string modId)
    {
        if (weaponClasses == null || weaponClasses.Count == 0)
        {
            return;
        }

        for (int i = weaponClasses.Count - 1; i >= 0; i--)
        {
            string resolved = WeaponClassRegistry.ResolveKeyForMod(modId, weaponClasses[i]);
            if (string.IsNullOrEmpty(resolved))
            {
                weaponClasses.RemoveAt(i);
            }
            else
            {
                weaponClasses[i] = resolved;
            }
        }
    }

    private void LoadCardTagsFromPath(string cardTagsPath)
    {
        string[] luaFiles = Directory.GetFiles(cardTagsPath, "*.lua", SearchOption.AllDirectories);
        Array.Sort(luaFiles, StringComparer.Ordinal);
        if (LuaManager.Instance != null)
        {
            foreach (string file in luaFiles)
            {
                LuaManager.Instance.LoadCardTagScript(file);
            }
        }
    }

    private void LoadUnitTagsFromPath(string unitTagsPath)
    {
        string[] luaFiles = Directory.GetFiles(unitTagsPath, "*.lua", SearchOption.AllDirectories);
        Array.Sort(luaFiles, StringComparer.Ordinal);
        if (LuaManager.Instance != null)
        {
            foreach (string file in luaFiles)
            {
                LuaManager.Instance.LoadUnitTagScript(file);
            }
        }
    }

    private void LoadChoicesFromPath(string choicesPath)
    {
        string[] luaFiles = Directory.GetFiles(choicesPath, "*.lua", SearchOption.AllDirectories);
        Array.Sort(luaFiles, StringComparer.Ordinal);
        if (LuaManager.Instance != null)
        {
            foreach (string file in luaFiles)
            {
                LuaManager.Instance.LoadChoiceScript(file);
            }
        }
    }

    private void LoadPredicatesFromPath(string predicatesPath)
    {
        string[] luaFiles = Directory.GetFiles(predicatesPath, "*.lua", SearchOption.AllDirectories);
        Array.Sort(luaFiles, StringComparer.Ordinal);
        if (LuaManager.Instance != null)
        {
            foreach (string file in luaFiles)
            {
                LuaManager.Instance.LoadPredicateScript(file);
            }
        }
    }

    /// <summary>
    /// 지정한 YAML/Balance 디렉터리의 card_upgrade_rates.yaml을 엄격 역직렬화하여
    /// CardUpgradeRateTable에 프로필 키 단위로 병합(오버라이드)합니다.
    /// </summary>
    public void LoadCardUpgradeRatesFromPath(string balancePath)
    {
        if (string.IsNullOrEmpty(balancePath) || !Directory.Exists(balancePath))
        {
            return;
        }

        string filePath = Path.Combine(balancePath, "card_upgrade_rates.yaml");
        if (!File.Exists(filePath))
        {
            return;
        }

        try
        {
            string yamlContent = File.ReadAllText(filePath);
            CardUpgradeRateTableData data = _yamlDeserializer.Deserialize<CardUpgradeRateTableData>(yamlContent);
            if (data == null || data.profiles == null || data.profiles.Count == 0)
            {
                return;
            }

            if (CardUpgradeRateTable == null)
            {
                CardUpgradeRateTable = CardUpgradeRateTableData.CreateDefault();
            }
            if (CardUpgradeRateTable.profiles == null)
            {
                CardUpgradeRateTable.profiles = new Dictionary<string, CardUpgradeRateProfileData>(StringComparer.OrdinalIgnoreCase);
            }

            foreach (KeyValuePair<string, CardUpgradeRateProfileData> kvp in data.profiles)
            {
                string rawKey = kvp.Key;
                CardUpgradeRateProfileData incoming = kvp.Value;
                if (string.IsNullOrWhiteSpace(rawKey) || incoming == null)
                {
                    continue;
                }

                if (!incoming.TryResolveProbabilities(out _, out _, out _, out _))
                {
                    Debug.LogWarning($"[ModLoader] 카드 강화 확률 프로필 '{rawKey}'의 가중치 합계가 0 이하이므로 무시됩니다: {filePath}");
                    continue;
                }

                string normalizedKey = rawKey.Trim().ToLowerInvariant();
                CardUpgradeRateProfileData cloned = incoming.Clone();
                if (cloned.choiceCount <= 0)
                {
                    int fallbackChoiceCount = 3;
                    if (CardUpgradeRateTable.TryGetProfile(normalizedKey, out CardUpgradeRateProfileData existing) && existing.choiceCount > 0)
                    {
                        fallbackChoiceCount = existing.choiceCount;
                    }
                    Debug.LogWarning($"[ModLoader] 카드 강화 확률 프로필 '{rawKey}'의 choiceCount({cloned.choiceCount})가 1 미만이므로 기존 값({fallbackChoiceCount})을 유지합니다: {filePath}");
                    cloned.choiceCount = fallbackChoiceCount;
                }

                CardUpgradeRateTable.profiles[normalizedKey] = cloned;
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[ModLoader] 카드 강화 확률 YAML 파싱 에러 ({filePath}):\n{e.Message}");
        }
    }

    /// <summary>
    /// 특정 층(Floor) 번호에 등장할 수 있는 랜덤 상호작용 이벤트 목록을 반환합니다.
    /// </summary>
    public List<InteractableData> GetRandomInteractablesForFloor(int floor)
    {
        List<InteractableData> list = new List<InteractableData>();
        foreach (var data in InteractableDatabase.Values)
        {
            if (data.eventAppearLevels != null && data.eventAppearLevels.Contains(floor))
            {
                list.Add(data);
            }
        }
        return list;
    }
}
