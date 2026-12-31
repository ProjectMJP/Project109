using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GameItem.Types;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using XLua;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>
/// [74] Core 모드 전체 YAML 엄격 역직렬화, 도메인 간 ID 교차 참조,
/// XLua 전수 청크 로드·샌드박스 초기화 및 UI 프리팹 무결성을 검증하는 EditMode 통합 테스트입니다.
/// </summary>
[TestFixture]
public class ModIntegrityEditTests
{
    private static readonly IDeserializer StrictDeserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private LuaManager _createdLuaManager;

    private static string CoreModRoot => Path.Combine(Application.streamingAssetsPath, "Mods", "Core");

    [TearDown]
    public void TearDown()
    {
        try
        {
            ModObjectFactory.DisposeCachedDescriptions();
            if (_createdLuaManager != null)
            {
                _createdLuaManager.Dispose();
                _createdLuaManager = null;
            }
        }
        finally
        {
            EditorTestResetUtility.ResetLuaAndModStaticState();
            EditorTestResetUtility.ResetTransientSingletons();

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();
        }
    }

    // =========================================================================
    // 1. Core 모드 9종 YAML 전수 엄격 역직렬화 (미정의 프로퍼티/타입 불일치 즉시 실패)
    // =========================================================================
    [Test]
    public void CoreMod_AllNineYamlDomains_DeserializeStrictlyWithoutUnmatchedProperties()
    {
        var errors = new List<string>();

        var cards = LoadYamlDomainStrictly<CardData>("Cards", d => d.cardName, errors);
        var relics = LoadYamlDomainStrictly<RelicData>("Relics", d => d.relicName, errors);
        var effects = LoadYamlDomainStrictly<EffectData>("Effects", d => d.effectName, errors);
        var enemies = LoadYamlDomainStrictly<NPCUnitData>("Enemies", d => d.unitId, errors);
        var battles = LoadYamlDomainStrictly<BattleData>("Battles", d => d.ID, errors);
        var starterKits = LoadYamlDomainStrictly<StarterKitData>("StarterKits", d => d.loadoutId, errors);
        var dialogues = LoadYamlDomainStrictly<DialogueData>("Dialogues", d => d.dialogueID, errors);
        var interactables = LoadYamlDomainStrictly<InteractableData>("Interactables", d => d.interactableID, errors);
        var dropTables = LoadYamlDomainStrictly<DropTableData>("DropTables", d => d.dropTableID, errors);

        Assert.IsEmpty(errors, "Core 모드 YAML 엄격 역직렬화 오류:\n" + string.Join("\n", errors));

        Assert.Greater(cards.Count, 0, "Cards YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(relics.Count, 0, "Relics YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(effects.Count, 0, "Effects YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(enemies.Count, 0, "Enemies YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(battles.Count, 0, "Battles YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(starterKits.Count, 0, "StarterKits YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(dialogues.Count, 0, "Dialogues YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(interactables.Count, 0, "Interactables YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(dropTables.Count, 0, "DropTables YAML이 1개 이상 로드되어야 합니다.");
    }

    // =========================================================================
    // 1-B. Core 모드 잔여 7종 YAML 전수 엄격 역직렬화 + 16개 YAML 폴더 완전성 검증
    // =========================================================================
    [Test]
    public void CoreMod_AllRemainingSevenYamlDomains_AndDirectoryCompleteness_DeserializeStrictly()
    {
        var errors = new List<string>();

        // 1. 개별 엔티티 스키마 2종 (CardUpgrades, Keywords)
        var cardUpgrades = LoadYamlDomainStrictly<CardUpgradeOptionData>("CardUpgrades", d => d.upgradeId, errors);
        var keywords = LoadYamlDomainStrictly<KeywordData>("Keywords", d => d.keywordId, errors);

        // 2. 레지스트리 번들 스키마 5종 (DamageTypes, WeaponClasses, Locations, Stats, VFXPresets)
        var damageTypes = LoadYamlRegistryIdsStrictly<DamageTypeData>("DamageTypes", ExtractDamageTypeIds, errors);
        var weaponClasses = LoadYamlRegistryIdsStrictly<WeaponClassData>("WeaponClasses", ExtractWeaponClassIds, errors);
        var locations = LoadYamlRegistryIdsStrictly<LocationTypeData>("Locations", ExtractLocationTypeIds, errors);
        var stats = LoadYamlRegistryIdsStrictly<StatTargetData>("Stats", ExtractStatTargetIds, errors);
        var vfxPresets = LoadYamlRegistryIdsStrictly<CombatVFXPresetData>("VFXPresets", ExtractVfxPresetIds, errors);

        // 2-B. 밸런스 확률 테이블 스키마 (Balance/card_upgrade_rates.yaml)
        string balanceRatePath = Path.Combine(CoreModRoot, "YAML", "Balance", "card_upgrade_rates.yaml");
        Assert.IsTrue(File.Exists(balanceRatePath), $"Core 카드 강화 확률 YAML이 존재해야 합니다: {balanceRatePath}");
        try
        {
            CardUpgradeRateTableData rateTable = StrictDeserializer.Deserialize<CardUpgradeRateTableData>(File.ReadAllText(balanceRatePath, Encoding.UTF8));
            Assert.IsNotNull(rateTable, "card_upgrade_rates.yaml 역직렬화 결과가 null입니다.");
            Assert.IsTrue(rateTable.TryGetProfile(CardUpgradeRateTableData.ForgeProfileKey, out CardUpgradeRateProfileData forgeProfile),
                "card_upgrade_rates.yaml에 'forge' 프로필이 필요합니다.");
            Assert.Greater(forgeProfile.choiceCount, 0, "forge 프로필 choiceCount는 1 이상이어야 합니다.");
            Assert.IsTrue(forgeProfile.TryResolveProbabilities(out _, out _, out _, out _), "forge 프로필 가중치 합계는 0보다 커야 합니다.");

            Assert.IsTrue(rateTable.TryGetProfile(CardUpgradeRateTableData.AltarProfileKey, out CardUpgradeRateProfileData altarProfile),
                "card_upgrade_rates.yaml에 'altar' 프로필이 필요합니다.");
            Assert.Greater(altarProfile.choiceCount, 0, "altar 프로필 choiceCount는 1 이상이어야 합니다.");
            Assert.IsTrue(altarProfile.TryResolveProbabilities(out _, out _, out _, out _), "altar 프로필 가중치 합계는 0보다 커야 합니다.");
        }
        catch (Exception e)
        {
            errors.Add($"[YAML:Balance/card_upgrade_rates.yaml] {e.Message}");
        }

        // 3. Core/YAML 하위 전체 디렉터리 누락 방지 (향후 신규 YAML 폴더 추가 시 미검증 방치 차단)
        var coveredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Cards", "Relics", "Effects", "Enemies", "Battles",
            "StarterKits", "Dialogues", "Interactables", "DropTables",
            "CardUpgrades", "Keywords", "DamageTypes", "WeaponClasses",
            "Locations", "Stats", "VFXPresets", "Balance"
        };

        string yamlRoot = Path.Combine(CoreModRoot, "YAML");
        Assert.IsTrue(Directory.Exists(yamlRoot), $"Core YAML 루트를 찾을 수 없습니다: {yamlRoot}");
        string[] actualDirs = Directory.GetDirectories(yamlRoot);
        for (int i = 0; i < actualDirs.Length; i++)
        {
            string folderName = Path.GetFileName(actualDirs[i]);
            if (!coveredFolders.Contains(folderName))
            {
                errors.Add($"[YAML:DirectoryCompleteness] 미검증 Core YAML 폴더 감지: '{folderName}' — ModIntegrityEditTests에 엄격 역직렬화 검증을 추가하세요.");
            }
        }

        Assert.IsEmpty(errors, "Core 모드 잔여 7종 YAML 엄격 역직렬화 및 폴더 완전성 오류:\n" + string.Join("\n", errors));

        Assert.Greater(cardUpgrades.Count, 0, "CardUpgrades YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(keywords.Count, 0, "Keywords YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(damageTypes.Count, 0, "DamageTypes YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(weaponClasses.Count, 0, "WeaponClasses YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(locations.Count, 0, "Locations YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(stats.Count, 0, "Stats YAML이 1개 이상 로드되어야 합니다.");
        Assert.Greater(vfxPresets.Count, 0, "VFXPresets YAML이 1개 이상 로드되어야 합니다.");
    }

    // =========================================================================
    // 3-B. Core 모드 전체 Lua 스크립트 C# Enum 멤버 실존성 리플렉션 전수 검증 (182-A)
    // =========================================================================
    [Test]
    public void CoreMod_AllLuaScripts_EnumMemberReferences_ExistOnExposedCSharpEnums()
    {
        var exposedEnums = new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["EventStructs.DamageFlag"] = typeof(EventStructs.DamageFlag),
            ["EventStructs.HealFlag"] = typeof(EventStructs.HealFlag),
            ["EventStructs.StaminaFlag"] = typeof(EventStructs.StaminaFlag),
            ["EventStructs.ShieldFlag"] = typeof(EventStructs.ShieldFlag),
            ["EventStructs.CardFlag"] = typeof(EventStructs.CardFlag),
            ["EventStructs.MoveFlag"] = typeof(EventStructs.MoveFlag),
            ["EventStructs.EffectFlag"] = typeof(EventStructs.EffectFlag),
            ["EventStructs.EventPriority"] = typeof(EventPriority),
            ["EventStructs.StatModifierOp"] = typeof(StatModifierOp),
            ["EventStructs.StatModifierLifetime"] = typeof(StatModifierLifetime),
            ["EventStructs.FacingZone"] = typeof(FacingZone),
            ["EventStructs.FacingHitRelation"] = typeof(FacingHitRelation),
            ["EventStructs.FacingOriginMode"] = typeof(FacingOriginMode),
            ["LookDirection"] = typeof(LookDirection),
            ["EnemyIntentType"] = typeof(EnemyIntentType),
            ["HazardTargetFaction"] = typeof(HazardTargetFaction)
        };

        var validEventStructsKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "DamageInfo", "HealInfo", "StaminaInfo", "TurnEndStaminaInfo",
            "ShieldInfo", "CardInfo", "MoveInfo", "EffectInfo",
            "DamageFlag", "HealFlag", "StaminaFlag", "ShieldFlag",
            "CardFlag", "MoveFlag", "EffectFlag", "EventPriority",
            "DamageTypeRegistry", "StatTargetRegistry", "CombatVFXPresetRegistry",
            "StatModifierOp", "StatModifierLifetime",
            "FacingZone", "FacingHitRelation", "FacingOriginMode",
            "CardTag", "UnitTag"
        };

        // LuaManager.cs의 InitLuaEnv()에서 향후 추가되는 노출 Enum/EventStructs 항목도 자동 반영
        DiscoverExposedLuaEnumsFromLuaManager(exposedEnums, validEventStructsKeys);

        foreach (KeyValuePair<string, Type> kvp in exposedEnums)
        {
            Assert.IsTrue(kvp.Value != null && kvp.Value.IsEnum,
                $"노출 Enum 매핑 '{kvp.Key}' -> '{kvp.Value?.FullName}'가 유효한 C# enum 타입이 아닙니다.");
        }

        // 1. 부정 검증(Negative Guard): 존재하지 않는 Enum 멤버/테이블 키는 차단하고, 주석·문자열은 무시해야 함
        var negativeErrors = new List<string>();
        ValidateLuaEnumMemberAccesses(
            "-- EventStructs.DamageFlag.IgnoredInComment\n" +
            "--[[ LookDirection.IgnoredInBlockComment ]]\n" +
            "local s = 'EventStructs.DamageFlag.IgnoredInString'\n" +
            "local ok = EventStructs.DamageFlag.Normal\n" +
            "local bad1 = EventStructs.DamageFlag.NonExistentFlag\n" +
            "local bad2 = LookDirection.InvalidDirection\n" +
            "local bad3 = EventStructs.NoSuchEnum.Value\n",
            "NegativeGuard.lua",
            exposedEnums,
            validEventStructsKeys,
            negativeErrors);
        Assert.AreEqual(3, negativeErrors.Count,
            $"부정 검증에서 정확히 3건의 미정의 Enum 참조를 검출해야 합니다. 실제({negativeErrors.Count}):\n" + string.Join("\n", negativeErrors));

        // 2. Core 모드 전체 Lua 스크립트 전수 검증
        string scriptsRoot = Path.Combine(CoreModRoot, "Scripts");
        Assert.IsTrue(Directory.Exists(scriptsRoot), $"Core Scripts 디렉터리를 찾을 수 없습니다: {scriptsRoot}");

        string[] allLuaFiles = Directory.GetFiles(scriptsRoot, "*.lua", SearchOption.AllDirectories);
        Assert.Greater(allLuaFiles.Length, 0, "Core 모드 Lua 스크립트가 1개 이상 존재해야 합니다.");

        var errors = new List<string>();
        for (int i = 0; i < allLuaFiles.Length; i++)
        {
            string filePath = allLuaFiles[i];
            string relPath = filePath.Substring(scriptsRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string content = File.ReadAllText(filePath, Encoding.UTF8);
            ValidateLuaEnumMemberAccesses(content, relPath, exposedEnums, validEventStructsKeys, errors);
        }

        Assert.IsEmpty(errors, "Core 모드 Lua Enum 멤버 실존성 검증 오류:\n" + string.Join("\n", errors));
    }

    // =========================================================================
    // 2. Core 모드 도메인 간 교차 참조(Cross-Reference) 전수 검증
    // =========================================================================
    [Test]
    public void CoreMod_AllCrossReferences_ResolveToExistingTargets()
    {
        var errors = new List<string>();

        var cards = LoadYamlDomainStrictly<CardData>("Cards", d => d.cardName, errors);
        var relics = LoadYamlDomainStrictly<RelicData>("Relics", d => d.relicName, errors);
        var effects = LoadYamlDomainStrictly<EffectData>("Effects", d => d.effectName, errors);
        var enemies = LoadYamlDomainStrictly<NPCUnitData>("Enemies", d => d.unitId, errors);
        var battles = LoadYamlDomainStrictly<BattleData>("Battles", d => d.ID, errors);
        var starterKits = LoadYamlDomainStrictly<StarterKitData>("StarterKits", d => d.loadoutId, errors);
        var dialogues = LoadYamlDomainStrictly<DialogueData>("Dialogues", d => d.dialogueID, errors);
        var interactables = LoadYamlDomainStrictly<InteractableData>("Interactables", d => d.interactableID, errors);
        var dropTables = LoadYamlDomainStrictly<DropTableData>("DropTables", d => d.dropTableID, errors);

        var cardLuaSet = CollectLuaBaseNames("Cards");
        var relicLuaSet = CollectLuaBaseNames("Relics");
        var effectLuaSet = CollectLuaBaseNames("Effects");
        var cardTagLuaSet = CollectLuaBaseNames("CardTags");
        var choiceLuaSet = CollectLuaBaseNames("Choices");

        // 2-1. CardData: Lua 스크립트, 기본 태그, 카드별 특수 분기(specialUpgrades)
        foreach (CardData card in cards.Values)
        {
            if (!cardLuaSet.Contains(card.cardName))
            {
                errors.Add($"[Card:{card.cardName}] 대응 Lua 스크립트 누락 (Scripts/Cards/{card.cardName}.lua)");
            }

            if (!string.IsNullOrWhiteSpace(card.vfxPreset) && !CombatVFXPresetUtility.TryParsePreset(card.vfxPreset, out _))
            {
                errors.Add($"[Card:{card.cardName}] vfxPreset '{card.vfxPreset}'가 유효한 CombatVFXPreset 값이 아닙니다.");
            }

            if (!string.IsNullOrWhiteSpace(card.vfxColor) && !CombatVFXPresetUtility.TryParseColor(card.vfxColor, out _))
            {
                errors.Add($"[Card:{card.cardName}] vfxColor '{card.vfxColor}'가 유효한 HTML 색상 형식이 아닙니다.");
            }

            if (card.defaultTags != null)
            {
                foreach (string tagName in card.defaultTags)
                {
                    if (!string.IsNullOrEmpty(tagName) && !cardTagLuaSet.Contains(tagName))
                    {
                        errors.Add($"[Card:{card.cardName}] defaultTags의 태그 '{tagName}'가 Scripts/CardTags에 존재하지 않습니다.");
                    }
                }
            }

            if (card.specialUpgrades != null)
            {
                for (int m = 0; m < card.specialUpgrades.Count; m++)
                {
                    CardUpgradeOptionData option = card.specialUpgrades[m];
                    if (option == null || string.IsNullOrEmpty(option.upgradeId))
                    {
                        errors.Add($"[Card:{card.cardName}] specialUpgrades[{m}]의 upgradeId가 비어 있습니다.");
                        continue;
                    }

                    if (option.addTags != null)
                    {
                        foreach (string tagName in option.addTags)
                        {
                            if (!string.IsNullOrEmpty(tagName) && !cardTagLuaSet.Contains(tagName))
                            {
                                errors.Add($"[Card:{card.cardName}] specialUpgrades[{option.upgradeId}].addTags의 태그 '{tagName}'가 Scripts/CardTags에 존재하지 않습니다.");
                            }
                        }
                    }
                }
            }
        }

        // 2-2. RelicData: Lua 스크립트, 업그레이드 대상 유물
        foreach (RelicData relic in relics.Values)
        {
            if (!relicLuaSet.Contains(relic.relicName))
            {
                errors.Add($"[Relic:{relic.relicName}] 대응 Lua 스크립트 누락 (Scripts/Relics/{relic.relicName}.lua)");
            }

            if (!string.IsNullOrEmpty(relic.upgradedRelicId) && !relics.ContainsKey(relic.upgradedRelicId))
            {
                errors.Add($"[Relic:{relic.relicName}] upgradedRelicId '{relic.upgradedRelicId}'가 Relics DB에 존재하지 않습니다.");
            }
        }

        // 2-3. EffectData: Lua 스크립트
        foreach (EffectData effect in effects.Values)
        {
            if (!effectLuaSet.Contains(effect.effectName))
            {
                errors.Add($"[Effect:{effect.effectName}] 대응 Lua 스크립트 누락 (Scripts/Effects/{effect.effectName}.lua)");
            }
        }

        // 2-4. BattleData: 등장 적 ID
        foreach (BattleData battle in battles.Values)
        {
            if (battle.monsterNames == null || battle.monsterNames.Count == 0)
            {
                errors.Add($"[Battle:{battle.ID}] monsterNames가 비어 있습니다.");
                continue;
            }

            foreach (string monsterName in battle.monsterNames)
            {
                if (string.IsNullOrEmpty(monsterName) || !enemies.ContainsKey(monsterName))
                {
                    errors.Add($"[Battle:{battle.ID}] monsterName '{monsterName}'가 Enemies DB에 존재하지 않습니다.");
                }
            }

            if (battle.requiredMonsters != null)
            {
                foreach (string reqMonster in battle.requiredMonsters)
                {
                    if (string.IsNullOrEmpty(reqMonster) || !enemies.ContainsKey(reqMonster))
                    {
                        errors.Add($"[Battle:{battle.ID}] requiredMonster '{reqMonster}'가 Enemies DB에 존재하지 않습니다.");
                    }
                }
            }

            if (battle.rewards != null)
            {
                foreach (RewardItemConfig reward in battle.rewards)
                {
                    if (reward == null) continue;

                    if (reward.rewardType == RewardType.SpecificCard)
                    {
                        if (string.IsNullOrWhiteSpace(reward.referenceID) || !cards.ContainsKey(reward.referenceID))
                        {
                            errors.Add($"[Battle:{battle.ID}] SpecificCard reward referenceID '{reward.referenceID}'가 Cards DB에 존재하지 않습니다.");
                        }
                    }
                    else if (reward.rewardType == RewardType.SpecificRelic)
                    {
                        if (string.IsNullOrWhiteSpace(reward.referenceID) || !relics.ContainsKey(reward.referenceID))
                        {
                            errors.Add($"[Battle:{battle.ID}] SpecificRelic reward referenceID '{reward.referenceID}'가 Relics DB에 존재하지 않습니다.");
                        }
                    }
                    else if ((reward.rewardType == RewardType.CardChoice ||
                              reward.rewardType == RewardType.Card ||
                              reward.rewardType == RewardType.Relic ||
                              reward.rewardType == RewardType.RelicChoice) &&
                             !string.IsNullOrEmpty(reward.referenceID))
                    {
                        bool exists = dropTables.ContainsKey(reward.referenceID) ||
                                      cards.ContainsKey(reward.referenceID) ||
                                      relics.ContainsKey(reward.referenceID);
                        if (!exists)
                        {
                            errors.Add($"[Battle:{battle.ID}] reward referenceID '{reward.referenceID}'가 DropTables/Cards/Relics DB에 존재하지 않습니다.");
                        }
                    }
                }
            }
        }

        // 2-5. StarterKitData: 시작 카드/유물/이펙트
        foreach (StarterKitData kit in starterKits.Values)
        {
            if (kit.startCards != null)
            {
                foreach (string cardId in kit.startCards)
                {
                    if (string.IsNullOrEmpty(cardId) || !cards.ContainsKey(cardId))
                    {
                        errors.Add($"[StarterKit:{kit.loadoutId}] startCard '{cardId}'가 Cards DB에 존재하지 않습니다.");
                    }
                }
            }

            if (kit.startRelics != null)
            {
                foreach (string relicId in kit.startRelics)
                {
                    if (string.IsNullOrEmpty(relicId) || !relics.ContainsKey(relicId))
                    {
                        errors.Add($"[StarterKit:{kit.loadoutId}] startRelic '{relicId}'가 Relics DB에 존재하지 않습니다.");
                    }
                }
            }

            if (kit.startEffects != null)
            {
                foreach (StartEffectInfo effectInfo in kit.startEffects)
                {
                    if (effectInfo == null || string.IsNullOrEmpty(effectInfo.effectName) || !effects.ContainsKey(effectInfo.effectName))
                    {
                        errors.Add($"[StarterKit:{kit.loadoutId}] startEffect '{effectInfo?.effectName}'가 Effects DB에 존재하지 않습니다.");
                    }
                }
            }
        }

        // 2-6. DialogueData: 시작 노드, 선택지 nextNodeID, Choice Lua 스크립트
        foreach (DialogueData dlg in dialogues.Values)
        {
            if (dlg.nodes == null || dlg.nodes.Count == 0)
            {
                errors.Add($"[Dialogue:{dlg.dialogueID}] nodes가 비어 있습니다.");
                continue;
            }

            var nodeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (DialogueNode node in dlg.nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.nodeID))
                {
                    errors.Add($"[Dialogue:{dlg.dialogueID}] nodeID가 비어 있는 노드가 있습니다.");
                    continue;
                }
                nodeIds.Add(node.nodeID);
            }

            if (string.IsNullOrEmpty(dlg.startNodeID) || !nodeIds.Contains(dlg.startNodeID))
            {
                errors.Add($"[Dialogue:{dlg.dialogueID}] startNodeID '{dlg.startNodeID}'가 nodes 내에 존재하지 않습니다.");
            }

            foreach (DialogueNode node in dlg.nodes)
            {
                if (node == null || node.choices == null) continue;
                foreach (ChoiceData choice in node.choices)
                {
                    if (choice == null) continue;
                    if (!string.IsNullOrEmpty(choice.nextNodeID) && !nodeIds.Contains(choice.nextNodeID))
                    {
                        errors.Add($"[Dialogue:{dlg.dialogueID}/{node.nodeID}] nextNodeID '{choice.nextNodeID}'가 존재하지 않습니다.");
                    }

                    if (!string.IsNullOrEmpty(choice.luaScript))
                    {
                        string key = LuaManager.NormalizeChoiceKey(choice.luaScript);
                        if (!choiceLuaSet.Contains(key))
                        {
                            errors.Add($"[Dialogue:{dlg.dialogueID}/{node.nodeID}] choice luaScript '{choice.luaScript}' (key={key})가 Scripts/Choices에 존재하지 않습니다.");
                        }
                    }
                }
            }
        }

        // 2-7. InteractableData: targetDialogueID, 보상 referenceID
        foreach (InteractableData interactable in interactables.Values)
        {
            if (!string.IsNullOrEmpty(interactable.targetDialogueID) && !dialogues.ContainsKey(interactable.targetDialogueID))
            {
                errors.Add($"[Interactable:{interactable.interactableID}] targetDialogueID '{interactable.targetDialogueID}'가 Dialogues DB에 존재하지 않습니다.");
            }

            if (interactable.rewardData != null && interactable.rewardData.rewards != null)
            {
                foreach (RewardItemConfig reward in interactable.rewardData.rewards)
                {
                    if (reward == null || string.IsNullOrEmpty(reward.referenceID)) continue;
                    if (reward.rewardType == RewardType.CardChoice || reward.rewardType == RewardType.Card || reward.rewardType == RewardType.Relic)
                    {
                        bool exists = dropTables.ContainsKey(reward.referenceID) ||
                                      cards.ContainsKey(reward.referenceID) ||
                                      relics.ContainsKey(reward.referenceID);
                        if (!exists)
                        {
                            errors.Add($"[Interactable:{interactable.interactableID}] reward referenceID '{reward.referenceID}'가 DropTables/Cards/Relics DB에 존재하지 않습니다.");
                        }
                    }
                }
            }
        }

        // 2-8. DropTableData: specificItemIDs
        foreach (DropTableData table in dropTables.Values)
        {
            if (table.specificItemIDs == null) continue;
            foreach (string itemId in table.specificItemIDs)
            {
                if (string.IsNullOrEmpty(itemId)) continue;
                if (!cards.ContainsKey(itemId) && !relics.ContainsKey(itemId))
                {
                    errors.Add($"[DropTable:{table.dropTableID}] specificItemID '{itemId}'가 Cards/Relics DB에 존재하지 않습니다.");
                }
            }
        }

        // 2-9. CardUpgrades: extraEffect / extraStatModifiers 유효성 검증
        var cardUpgrades = LoadYamlDomainStrictly<CardUpgradeOptionData>("CardUpgrades", d => d.upgradeId, errors);
        StatTargetRegistry.Reset();
        string statsPath = Path.Combine(CoreModRoot, "YAML", "Stats");
        if (Directory.Exists(statsPath))
        {
            ModLoader.LoadStatTargetsFromPath(statsPath, StatTargetRegistry.CoreModId);
        }
        foreach (CardUpgradeOptionData upgrade in cardUpgrades.Values)
        {
            if (upgrade.extraEffect != null && !string.IsNullOrEmpty(upgrade.extraEffect.effectId) &&
                !effects.ContainsKey(upgrade.extraEffect.effectId))
            {
                errors.Add($"[CardUpgrade:{upgrade.upgradeId}] extraEffect.effectId '{upgrade.extraEffect.effectId}'가 Effects DB에 존재하지 않습니다.");
            }
            if (upgrade.extraStatModifiers != null)
            {
                for (int i = 0; i < upgrade.extraStatModifiers.Count; i++)
                {
                    CardUpgradeStatModifierData mod = upgrade.extraStatModifiers[i];
                    if (mod == null) continue;
                    if (string.IsNullOrEmpty(mod.statKey) || !StatTargetRegistry.IsRegistered(mod.statKey))
                    {
                        errors.Add($"[CardUpgrade:{upgrade.upgradeId}] extraStatModifiers[{i}].statKey '{mod.statKey}'가 StatTargetRegistry에 존재하지 않습니다.");
                    }
                    if (!Enum.TryParse<StatModifierOp>(mod.op, ignoreCase: true, out _))
                    {
                        errors.Add($"[CardUpgrade:{upgrade.upgradeId}] extraStatModifiers[{i}].op '{mod.op}'가 유효한 StatModifierOp가 아닙니다.");
                    }
                    if (!Enum.TryParse<StatModifierLifetime>(mod.lifetime, ignoreCase: true, out _))
                    {
                        errors.Add($"[CardUpgrade:{upgrade.upgradeId}] extraStatModifiers[{i}].lifetime '{mod.lifetime}'가 유효한 StatModifierLifetime가 아닙니다.");
                    }
                }
            }
        }

        Assert.IsEmpty(errors, "Core 모드 교차 참조 무결성 오류:\n" + string.Join("\n", errors));
    }

    // =========================================================================
    // 3. Core 모드 전체 Lua 스크립트 XLua 청크 로드 & 샌드박스 초기화 전수 검증
    // =========================================================================
    [Test]
    public void CoreMod_AllLuaScripts_CompileAndInitializeInSandboxWithoutErrors()
    {
        LuaManager luaManager = CreateIsolatedLuaManager();
        string scriptsRoot = Path.Combine(CoreModRoot, "Scripts");
        Assert.IsTrue(Directory.Exists(scriptsRoot), $"Core Scripts 디렉터리를 찾을 수 없습니다: {scriptsRoot}");

        luaManager.AddSearchPath(scriptsRoot);

        // 샌드박스 전역 격리 확인 (CS/io/os/package/dofile/loadfile/load == nil, debug는 traceback만 허용)
        object[] sandboxCheck = luaManager.luaEnv.DoString(
            "return CS == nil, io == nil, os == nil, package == nil, dofile == nil, loadfile == nil, load == nil, (debug == nil or (debug.sethook == nil and debug.getinfo == nil))");
        Assert.IsTrue((bool)sandboxCheck[0], "XLua 샌드박스에서 CS 전역이 제거되어야 합니다.");
        Assert.IsTrue((bool)sandboxCheck[1], "XLua 샌드박스에서 io 전역이 제거되어야 합니다.");
        Assert.IsTrue((bool)sandboxCheck[2], "XLua 샌드박스에서 os 전역이 제거되어야 합니다.");
        Assert.IsTrue((bool)sandboxCheck[3], "XLua 샌드박스에서 package 전역이 제거되어야 합니다.");
        Assert.IsTrue((bool)sandboxCheck[4], "XLua 샌드박스에서 dofile 전역이 제거되어야 합니다.");
        Assert.IsTrue((bool)sandboxCheck[5], "XLua 샌드박스에서 loadfile 전역이 제거되어야 합니다.");
        Assert.IsTrue((bool)sandboxCheck[6], "XLua 샌드박스에서 load 전역이 제거되어야 합니다.");
        Assert.IsTrue((bool)sandboxCheck[7], "XLua 샌드박스에서 debug 리플렉션 함수가 제거되어야 합니다.");

        string[] allLuaFiles = Directory.GetFiles(scriptsRoot, "*.lua", SearchOption.AllDirectories);
        Assert.Greater(allLuaFiles.Length, 0, "Core 모드 Lua 스크립트가 1개 이상 존재해야 합니다.");

        var errors = new List<string>();
        foreach (string filePath in allLuaFiles)
        {
            string relPath = filePath.Substring(scriptsRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string topFolder = relPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            string baseName = Path.GetFileNameWithoutExtension(filePath);

            // 3-1. LoadString으로 Lua 5.3 구문 파싱 검증 (UTF-8 BOM 제거)
            try
            {
                string scriptText = File.ReadAllText(filePath, Encoding.UTF8);
                LuaFunction compiledChunk = luaManager.luaEnv.LoadString(scriptText, relPath);
                if (compiledChunk == null)
                {
                    errors.Add($"[LuaSyntax:{relPath}] LoadString이 null을 반환했습니다.");
                    continue;
                }
                compiledChunk.Dispose();
            }
            catch (Exception ex)
            {
                errors.Add($"[LuaSyntax:{relPath}] 구문 오류: {ex.Message}");
                continue;
            }

            // 3-2. 카테고리별 최상위 스코프 샌드박스 초기화 검증
            if (string.Equals(topFolder, "Cards", StringComparison.OrdinalIgnoreCase))
            {
                if (ModAssetLoader.TryLoadLuaPrototype(filePath, baseName, "CardData", new[] { "card" }, null, luaManager.luaEnv, out LuaTable proto))
                {
                    proto.Dispose();
                }
                else
                {
                    errors.Add($"[LuaInit:{relPath}] Card 프로토타입 로드 실패");
                }
            }
            else if (string.Equals(topFolder, "Relics", StringComparison.OrdinalIgnoreCase))
            {
                if (ModAssetLoader.TryLoadLuaPrototype(filePath, baseName, "RelicData", new[] { "relic" }, null, luaManager.luaEnv, out LuaTable proto))
                {
                    proto.Dispose();
                }
                else
                {
                    errors.Add($"[LuaInit:{relPath}] Relic 프로토타입 로드 실패");
                }
            }
            else if (string.Equals(topFolder, "Effects", StringComparison.OrdinalIgnoreCase))
            {
                if (ModAssetLoader.TryLoadLuaPrototype(filePath, baseName, "EffectData", new[] { "effect" }, null, luaManager.luaEnv, out LuaTable proto))
                {
                    proto.Dispose();
                }
                else
                {
                    errors.Add($"[LuaInit:{relPath}] Effect 프로토타입 로드 실패");
                }
            }
            else if (string.Equals(topFolder, "Enemies", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(topFolder, "NPCs", StringComparison.OrdinalIgnoreCase))
            {
                if (ModAssetLoader.TryLoadLuaPrototype(filePath, baseName, "NPCUnitData", new[] { "enemy", "npc" }, null, luaManager.luaEnv, out LuaTable proto))
                {
                    proto.Dispose();
                }
                else
                {
                    errors.Add($"[LuaInit:{relPath}] Enemy/NPC 프로토타입 로드 실패");
                }
            }
            else if (string.Equals(topFolder, "CardTags", StringComparison.OrdinalIgnoreCase))
            {
                LuaTable tagProto = luaManager.LoadCardTagScript(filePath);
                if (tagProto == null)
                {
                    errors.Add($"[LuaInit:{relPath}] CardTag 프로토타입 로드 실패");
                }
            }
            else if (string.Equals(topFolder, "UnitTags", StringComparison.OrdinalIgnoreCase))
            {
                LuaTable tagProto = luaManager.LoadUnitTagScript(filePath);
                if (tagProto == null)
                {
                    errors.Add($"[LuaInit:{relPath}] UnitTag 프로토타입 로드 실패");
                }
            }
            else if (string.Equals(topFolder, "Choices", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(topFolder, "Choice", StringComparison.OrdinalIgnoreCase))
            {
                if (!luaManager.LoadChoiceScript(filePath))
                {
                    errors.Add($"[LuaInit:{relPath}] Choice 격리 환경 로드 실패");
                }
            }
        }

        Assert.IsEmpty(errors, "Core 모드 Lua 전수 검증 오류:\n" + string.Join("\n", errors));
    }

    // =========================================================================
    // 4. 핵심 UI 프리팹 Missing Script, 중첩 Canvas 및 UIManager 레이어 바인딩 검증
    // =========================================================================
    [Test]
    public void UIPrefabs_AllHaveNoMissingScripts_NoNestedCanvas_AndCoreBindingsValid()
    {
        string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefab/UI" });
        Assert.Greater(prefabGuids.Length, 0, "Assets/Prefab/UI 하위에 프리팹이 1개 이상 존재해야 합니다.");

        var errors = new List<string>();
        UIManager uiManagerPrefabComp = null;

        foreach (string guid in prefabGuids)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                errors.Add($"[UIPrefab:{assetPath}] 프리팹 로드 실패");
                continue;
            }

            // 4-1. Missing Script 검사
            Component[] components = prefab.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] == null)
                {
                    errors.Add($"[UIPrefab:{assetPath}] Missing Script 컴포넌트가 감지되었습니다.");
                    break;
                }
            }

            // 4-2. 중첩 Canvas / CanvasScaler 금지 검사 (UIManager, FadeCanvas 제외)
            string fileName = Path.GetFileName(assetPath);
            bool isAllowedCanvasRoot = string.Equals(fileName, "UIManager.prefab", StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(fileName, "FadeCanvas.prefab", StringComparison.OrdinalIgnoreCase);
            if (!isAllowedCanvasRoot)
            {
                if (prefab.GetComponentsInChildren<Canvas>(true).Length > 0)
                {
                    errors.Add($"[UIPrefab:{assetPath}] 중첩 Canvas 컴포넌트가 감지되었습니다 (UI_PREFAB_GUIDELINE 위반).");
                }
                if (prefab.GetComponentsInChildren<CanvasScaler>(true).Length > 0)
                {
                    errors.Add($"[UIPrefab:{assetPath}] 중첩 CanvasScaler 컴포넌트가 감지되었습니다 (UI_PREFAB_GUIDELINE 위반).");
                }
            }

            if (string.Equals(fileName, "UIManager.prefab", StringComparison.OrdinalIgnoreCase))
            {
                uiManagerPrefabComp = prefab.GetComponent<UIManager>();
            }
        }

        // 4-3. UIManager.prefab 핵심 4개 레이어 캔버스 바인딩 확인
        Assert.IsNotNull(uiManagerPrefabComp, "Assets/Prefab/UI/UIManager.prefab에서 UIManager 컴포넌트를 찾을 수 없습니다.");
        if (uiManagerPrefabComp.worldUILayer == null) errors.Add("[UIManager.prefab] worldUILayer가 null입니다.");
        if (uiManagerPrefabComp.normalUILayer == null) errors.Add("[UIManager.prefab] normalUILayer가 null입니다.");
        if (uiManagerPrefabComp.topUILayer == null) errors.Add("[UIManager.prefab] topUILayer가 null입니다.");
        if (uiManagerPrefabComp.popupUILayer == null) errors.Add("[UIManager.prefab] popupUILayer가 null입니다.");

        Assert.IsEmpty(errors, "UI 프리팹 무결성 오류:\n" + string.Join("\n", errors));
    }

    // =========================================================================
    // 5. 부정 검증(Negative Guard): 엄격 YAML 파서 및 XLua LoadString이 불량 입력을 반드시 거부하는지 검증
    // =========================================================================
    [Test]
    public void StrictValidationMachinery_RejectsUnknownYamlKey_AndBrokenLuaSyntax()
    {
        const string invalidCardYaml = "cardName: \"NegativeTestCard\"\nunknownTypoField: 999\n";
        Assert.Throws<YamlException>(() => StrictDeserializer.Deserialize<CardData>(invalidCardYaml),
            "엄격 YAML 역직렬화는 미정의 프로퍼티를 즉시 예외로 거부해야 합니다.");

        LuaManager luaManager = CreateIsolatedLuaManager();
        const string brokenLua = "local function broken(\n  return 1\n";
        Assert.Throws<LuaException>(() =>
        {
            LuaFunction fn = luaManager.luaEnv.LoadString(brokenLua, "NegativeSyntaxTest.lua");
            fn?.Dispose();
        }, "XLua LoadString은 구문이 깨진 Lua 스크립트를 즉시 LuaException으로 거부해야 합니다.");
    }

    // =========================================================================
    // 내부 헬퍼
    // =========================================================================
    private static Dictionary<string, T> LoadYamlDomainStrictly<T>(
        string yamlSubFolder,
        Func<T, string> keySelector,
        List<string> errors) where T : class
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        string folderPath = Path.Combine(CoreModRoot, "YAML", yamlSubFolder);
        if (!Directory.Exists(folderPath))
        {
            errors.Add($"[YAML:{yamlSubFolder}] 폴더를 찾을 수 없습니다: {folderPath}");
            return result;
        }

        string[] yamlFiles = Directory.GetFiles(folderPath, "*.yaml", SearchOption.AllDirectories);
        foreach (string filePath in yamlFiles)
        {
            string fileName = Path.GetFileName(filePath);
            try
            {
                string content = File.ReadAllText(filePath, Encoding.UTF8);
                T data = StrictDeserializer.Deserialize<T>(content);
                if (data == null)
                {
                    errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 역직렬화 결과가 null입니다.");
                    continue;
                }

                string key = keySelector(data);
                if (string.IsNullOrWhiteSpace(key))
                {
                    errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 고유 ID가 비어 있습니다.");
                    continue;
                }

                if (result.ContainsKey(key))
                {
                    errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 중복 ID 감지: '{key}'");
                    continue;
                }

                result[key] = data;
            }
            catch (Exception ex)
            {
                errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 파싱 실패: {ex.Message}");
            }
        }

        return result;
    }

    private static List<string> LoadYamlRegistryIdsStrictly<T>(
        string yamlSubFolder,
        Action<T, string, List<string>, List<string>> idExtractor,
        List<string> errors) where T : class
    {
        var collectedIds = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string folderPath = Path.Combine(CoreModRoot, "YAML", yamlSubFolder);
        if (!Directory.Exists(folderPath))
        {
            errors.Add($"[YAML:{yamlSubFolder}] 폴더를 찾을 수 없습니다: {folderPath}");
            return collectedIds;
        }

        string[] yamlFiles = Directory.GetFiles(folderPath, "*.yaml", SearchOption.AllDirectories);
        Array.Sort(yamlFiles, StringComparer.Ordinal);
        if (yamlFiles.Length == 0)
        {
            errors.Add($"[YAML:{yamlSubFolder}] 폴더 내에 *.yaml 파일이 없습니다.");
            return collectedIds;
        }

        for (int i = 0; i < yamlFiles.Length; i++)
        {
            string filePath = yamlFiles[i];
            string fileName = Path.GetFileName(filePath);
            try
            {
                string content = File.ReadAllText(filePath, Encoding.UTF8);
                T data = StrictDeserializer.Deserialize<T>(content);
                if (data == null)
                {
                    errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 역직렬화 결과가 null입니다.");
                    continue;
                }

                var fileIds = new List<string>();
                idExtractor(data, $"{yamlSubFolder}/{fileName}", fileIds, errors);
                if (fileIds.Count == 0)
                {
                    errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 선언된 항목 ID가 0건입니다.");
                    continue;
                }

                for (int j = 0; j < fileIds.Count; j++)
                {
                    string id = fileIds[j];
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 빈 ID 항목이 포함되어 있습니다.");
                        continue;
                    }

                    if (!seenIds.Add(id))
                    {
                        errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 중복 ID 감지: '{id}'");
                        continue;
                    }

                    collectedIds.Add(id);
                }
            }
            catch (Exception ex)
            {
                errors.Add($"[YAML:{yamlSubFolder}/{fileName}] 파싱 실패: {ex.Message}");
            }
        }

        return collectedIds;
    }

    private static void ExtractDamageTypeIds(DamageTypeData data, string label, List<string> ids, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(data.damageTypeId)) ids.Add(data.damageTypeId.Trim());
        if (data.damageTypes != null)
        {
            for (int i = 0; i < data.damageTypes.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(data.damageTypes[i]))
                    errors.Add($"[YAML:{label}] damageTypes[{i}]가 비어 있습니다.");
                else
                    ids.Add(data.damageTypes[i].Trim());
            }
        }
    }

    private static void ExtractWeaponClassIds(WeaponClassData data, string label, List<string> ids, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(data.weaponClassId)) ids.Add(data.weaponClassId.Trim());
        if (data.weaponClasses != null)
        {
            for (int i = 0; i < data.weaponClasses.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(data.weaponClasses[i]))
                    errors.Add($"[YAML:{label}] weaponClasses[{i}]가 비어 있습니다.");
                else
                    ids.Add(data.weaponClasses[i].Trim());
            }
        }
        if (data.entries != null)
        {
            for (int i = 0; i < data.entries.Count; i++)
            {
                WeaponClassEntryData entry = data.entries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.weaponClassId))
                    errors.Add($"[YAML:{label}] entries[{i}].weaponClassId가 비어 있습니다.");
                else
                    ids.Add(entry.weaponClassId.Trim());
            }
        }
    }

    private static void ExtractLocationTypeIds(LocationTypeData data, string label, List<string> ids, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(data.locationId)) ids.Add(data.locationId.Trim());
        if (data.locations != null)
        {
            for (int i = 0; i < data.locations.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(data.locations[i]))
                    errors.Add($"[YAML:{label}] locations[{i}]가 비어 있습니다.");
                else
                    ids.Add(data.locations[i].Trim());
            }
        }
        if (data.entries != null)
        {
            for (int i = 0; i < data.entries.Count; i++)
            {
                LocationTypeEntryData entry = data.entries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.locationId))
                    errors.Add($"[YAML:{label}] entries[{i}].locationId가 비어 있습니다.");
                else
                    ids.Add(entry.locationId.Trim());
            }
        }
    }

    private static void ExtractStatTargetIds(StatTargetData data, string label, List<string> ids, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(data.statId)) ids.Add(data.statId.Trim());
        if (data.stats != null)
        {
            for (int i = 0; i < data.stats.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(data.stats[i]))
                    errors.Add($"[YAML:{label}] stats[{i}]가 비어 있습니다.");
                else
                    ids.Add(data.stats[i].Trim());
            }
        }
        if (data.entries != null)
        {
            for (int i = 0; i < data.entries.Count; i++)
            {
                StatTargetEntryData entry = data.entries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.statId))
                    errors.Add($"[YAML:{label}] entries[{i}].statId가 비어 있습니다.");
                else
                    ids.Add(entry.statId.Trim());
            }
        }
    }

    private static void ExtractVfxPresetIds(CombatVFXPresetData data, string label, List<string> ids, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(data.presetId)) ids.Add(data.presetId.Trim());
        if (data.presets != null)
        {
            for (int i = 0; i < data.presets.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(data.presets[i]))
                    errors.Add($"[YAML:{label}] presets[{i}]가 비어 있습니다.");
                else
                    ids.Add(data.presets[i].Trim());
            }
        }
        if (data.entries != null)
        {
            for (int i = 0; i < data.entries.Count; i++)
            {
                CombatVFXPresetEntryData entry = data.entries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.presetId))
                    errors.Add($"[YAML:{label}] entries[{i}].presetId가 비어 있습니다.");
                else
                    ids.Add(entry.presetId.Trim());
            }
        }
    }

    private static readonly Regex LuaCommentOrStringRegex = new Regex(
        @"--\[(=*)\[[\s\S]*?\]\1\]|--[^\r\n]*|""(?:\\.|[^""\\\r\n])*""|'(?:\\.|[^'\\\r\n])*'",
        RegexOptions.Compiled);

    private static readonly Regex LuaEventStructsAccessRegex = new Regex(
        @"(?<![A-Za-z0-9_.:])EventStructs\.([A-Za-z_][A-Za-z0-9_]*)(?:\.([A-Za-z_][A-Za-z0-9_]*))?",
        RegexOptions.Compiled);

    private static readonly Regex LuaCsBindingLineRegex = new Regex(
        @"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*CS\.([A-Za-z_][A-Za-z0-9_.]*)\s*,?\s*$",
        RegexOptions.Compiled);

    private static void DiscoverExposedLuaEnumsFromLuaManager(
        Dictionary<string, Type> exposedEnums,
        HashSet<string> validEventStructsKeys)
    {
        string luaManagerPath = Path.Combine(Application.dataPath, "Scripts", "Lua", "LuaManager.cs");
        if (!File.Exists(luaManagerPath))
        {
            return;
        }

        Assembly runtimeAssembly = typeof(CardData).Assembly;
        string[] lines = File.ReadAllLines(luaManagerPath, Encoding.UTF8);
        bool inInitLuaEnv = false;
        bool inEventStructsTable = false;
        bool inUnityEngineTable = false;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (!inInitLuaEnv)
            {
                if (line.Contains("EventStructs = {"))
                {
                    inInitLuaEnv = true;
                    inEventStructsTable = true;
                }
                continue;
            }

            if (line.Contains("CS = nil"))
            {
                break;
            }

            if (inEventStructsTable)
            {
                if (line.Trim() == "}")
                {
                    inEventStructsTable = false;
                    continue;
                }

                Match tableMatch = LuaCsBindingLineRegex.Match(line);
                if (tableMatch.Success)
                {
                    string alias = tableMatch.Groups[1].Value;
                    string csTypeName = tableMatch.Groups[2].Value;
                    validEventStructsKeys.Add(alias);

                    Type resolved = runtimeAssembly.GetType(csTypeName);
                    if (resolved != null && resolved.IsEnum)
                    {
                        exposedEnums["EventStructs." + alias] = resolved;
                    }
                }
                continue;
            }

            if (line.Contains("UnityEngine = {"))
            {
                inUnityEngineTable = true;
                continue;
            }
            if (inUnityEngineTable)
            {
                if (line.Trim() == "}")
                {
                    inUnityEngineTable = false;
                }
                continue;
            }

            Match globalMatch = LuaCsBindingLineRegex.Match(line);
            if (globalMatch.Success)
            {
                string alias = globalMatch.Groups[1].Value;
                string csTypeName = globalMatch.Groups[2].Value;
                Type resolved = runtimeAssembly.GetType(csTypeName);
                if (resolved != null && resolved.IsEnum)
                {
                    exposedEnums[alias] = resolved;
                }
            }
        }
    }

    private static string StripLuaCommentsAndStringsPreservingLines(string luaSource)
    {
        if (string.IsNullOrEmpty(luaSource)) return string.Empty;

        return LuaCommentOrStringRegex.Replace(luaSource, match =>
        {
            string value = match.Value;
            if (value.IndexOf('\n') < 0)
            {
                return " ";
            }

            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] == '\n') sb.Append('\n');
            }
            return sb.ToString();
        });
    }

    private static int GetLineNumberAtIndex(string text, int index)
    {
        int line = 1;
        int limit = Math.Min(index, text.Length);
        for (int i = 0; i < limit; i++)
        {
            if (text[i] == '\n') line++;
        }
        return line;
    }

    private static void ValidateLuaEnumMemberAccesses(
        string luaSource,
        string displayPath,
        Dictionary<string, Type> exposedEnums,
        HashSet<string> validEventStructsKeys,
        List<string> errors)
    {
        string cleaned = StripLuaCommentsAndStringsPreservingLines(luaSource);

        var memberCache = new Dictionary<Type, HashSet<string>>();
        HashSet<string> GetEnumMembers(Type enumType)
        {
            if (!memberCache.TryGetValue(enumType, out HashSet<string> set))
            {
                set = new HashSet<string>(Enum.GetNames(enumType), StringComparer.Ordinal);
                memberCache[enumType] = set;
            }
            return set;
        }

        // 1. EventStructs.<Key>(.<Member>)? 검증
        MatchCollection eventMatches = LuaEventStructsAccessRegex.Matches(cleaned);
        for (int i = 0; i < eventMatches.Count; i++)
        {
            Match m = eventMatches[i];
            string key = m.Groups[1].Value;
            bool hasMember = m.Groups[2].Success;
            string member = hasMember ? m.Groups[2].Value : null;
            int line = GetLineNumberAtIndex(cleaned, m.Index);

            if (!validEventStructsKeys.Contains(key))
            {
                errors.Add($"[LuaEnum:{displayPath}:L{line}] 'EventStructs.{key}'는 LuaManager.InitLuaEnv()에 노출되지 않은 항목입니다.");
                continue;
            }

            if (hasMember && exposedEnums.TryGetValue("EventStructs." + key, out Type enumType))
            {
                if (!GetEnumMembers(enumType).Contains(member))
                {
                    errors.Add($"[LuaEnum:{displayPath}:L{line}] 'EventStructs.{key}.{member}'가 C# enum '{enumType.FullName}'에 존재하지 않습니다.");
                }
            }
        }

        // 2. 전역 노출 Enum (<GlobalEnum>.<Member>) 검증
        var topLevelNames = new List<string>();
        foreach (string key in exposedEnums.Keys)
        {
            if (!key.StartsWith("EventStructs.", StringComparison.Ordinal))
            {
                topLevelNames.Add(Regex.Escape(key));
            }
        }

        if (topLevelNames.Count > 0)
        {
            string pattern = $@"(?<![A-Za-z0-9_.:])({string.Join("|", topLevelNames)})\.([A-Za-z_][A-Za-z0-9_]*)";
            MatchCollection globalMatches = Regex.Matches(cleaned, pattern);
            for (int i = 0; i < globalMatches.Count; i++)
            {
                Match m = globalMatches[i];
                string enumAlias = m.Groups[1].Value;
                string member = m.Groups[2].Value;
                int line = GetLineNumberAtIndex(cleaned, m.Index);

                if (exposedEnums.TryGetValue(enumAlias, out Type enumType) &&
                    !GetEnumMembers(enumType).Contains(member))
                {
                    errors.Add($"[LuaEnum:{displayPath}:L{line}] '{enumAlias}.{member}'가 C# enum '{enumType.FullName}'에 존재하지 않습니다.");
                }
            }
        }
    }

    private static HashSet<string> CollectLuaBaseNames(string scriptSubFolder)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string folderPath = Path.Combine(CoreModRoot, "Scripts", scriptSubFolder);
        if (!Directory.Exists(folderPath)) return set;

        foreach (string file in Directory.GetFiles(folderPath, "*.lua", SearchOption.AllDirectories))
        {
            set.Add(Path.GetFileNameWithoutExtension(file));
        }
        return set;
    }

    private LuaManager CreateIsolatedLuaManager()
    {
        EditorTestResetUtility.ResetLuaAndModStaticState();
        EditorTestResetUtility.ResetTransientSingletons();

        GameObject luaGo = new GameObject("TestModIntegrityLuaManager");
        _createdObjects.Add(luaGo);

        LuaManager luaManager = luaGo.AddComponent<LuaManager>();
        SetStaticField<LuaManager>("_instance", luaManager);
        SetStaticField<LuaManager>("_isShuttingDown", false);
        InvokePrivateMethod(luaManager, "InitLuaEnv");
        _createdLuaManager = luaManager;
        return luaManager;
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static void InvokeStaticMethod<T>(string methodName)
    {
        InvokeStaticMethod(typeof(T), methodName);
    }

    private static void InvokeStaticMethod(Type targetType, string methodName)
    {
        MethodInfo method = targetType.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{targetType.Name}.{methodName} 정적 메서드를 찾을 수 없습니다.");
        method.Invoke(null, null);
    }

    // =========================================================================
    // 5. IL2CPP link.xml 및 GenConfig Lua 화이트리스트 보존 동기화 검증 ([154])
    // =========================================================================
    [Test]
    public void LinkXml_And_GenConfig_PreserveAllRequiredYamlAndLuaTypes()
    {
        string linkXmlPath = Path.Combine(Application.dataPath, "link.xml");
        Assert.IsTrue(File.Exists(linkXmlPath), $"Assets/link.xml 파일이 존재해야 합니다: {linkXmlPath}");

        XDocument doc = XDocument.Load(linkXmlPath);
        Assert.IsNotNull(doc.Root, "link.xml 루트 <linker> 요소가 필요합니다.");
        Assert.AreEqual("linker", doc.Root.Name.LocalName);

        var assemblies = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (XElement elem in doc.Root.Elements("assembly"))
        {
            string fullName = (string)elem.Attribute("fullname");
            if (!string.IsNullOrEmpty(fullName))
            {
                assemblies[fullName] = elem;
            }
        }

        // 1. YamlDotNet 전체 보존 확인
        Assert.IsTrue(assemblies.TryGetValue("YamlDotNet", out XElement yamlAssembly), "YamlDotNet 어셈블리 보존 항목이 필요합니다.");
        Assert.AreEqual("all", (string)yamlAssembly.Attribute("preserve"));

        // 2. Assembly-CSharp 필수 네임스페이스 및 YAML/세이브 DTO 보존 확인
        Assert.IsTrue(assemblies.TryGetValue("Assembly-CSharp", out XElement gameAssembly), "Assembly-CSharp 어셈블리 항목이 필요합니다.");
        var preservedNamespaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement ns in gameAssembly.Elements("namespace"))
        {
            if ((string)ns.Attribute("preserve") == "all")
            {
                preservedNamespaces.Add((string)ns.Attribute("fullname"));
            }
        }
        CollectionAssert.Contains(preservedNamespaces, "EventStructs");
        CollectionAssert.Contains(preservedNamespaces, "GameItem.Types");
        CollectionAssert.Contains(preservedNamespaces, "CardTypes");

        var preservedGameTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement t in gameAssembly.Elements("type"))
        {
            if ((string)t.Attribute("preserve") == "all")
            {
                preservedGameTypes.Add((string)t.Attribute("fullname"));
            }
        }

        string[] requiredGameTypes =
        {
            "AssetData", "BattleData", "CardData", "CardUpgradeTier", "RolledUpgradeChoice", "CardUpgradeOptionData",
            "CardUpgradeExtraEffectData", "CardUpgradeStatModifierData",
            "CardUpgradeRateProfileData", "CardUpgradeRateTableData",
            "CharacterStat", "CustomStatEntry", "StatTargetEntryData", "StatTargetData", "StatTargetMetadata", "StatTargetRegistry",
            "DamageTypeData", "DialogueData", "DialogueNode", "ChoiceData", "DropTableData",
            "EffectArea", "EffectType", "EffectClockType", "EffectExpirationType", "EffectData", "InteractableData",
            "KeywordData", "ModData", "NPCUnitData", "RelicData", "RewardItemConfig", "RewardData",
            "PendingRewardEntry", "PendingRewardSession", "StartEffectInfo", "WeaponLoreEntry", "StarterKitData",
            "WeaponClassData", "WeaponClassEntryData",
            "LocationTypeData", "LocationTypeEntryData", "LocationTypeMetadata", "LocationTypeRegistry",
            "CombatVFXPresetData", "CombatVFXPresetEntryData", "CombatVFXPresetMetadata", "CombatVFXPresetRegistry",
            "CombatVFXRequest", "CombatVFXServiceLocator", "ICombatVFXService",
            "TooltipSemanticCategory", "TruthKeyType", "ExtraEncountType", "BattleExtraRewardType",
            "HazardTargetFaction", "NPCUnitController", "RunSaveData", "CardSaveEntry", "RelicSaveEntry",
            "SaveSystem/LegacyRelicNamesV0Envelope"
        };
        foreach (string typeName in requiredGameTypes)
        {
            Assert.IsTrue(preservedGameTypes.Contains(typeName), $"link.xml Assembly-CSharp에 '{typeName}' preserve=\"all\" 누락");
        }

        // 3. UnityEngine.CoreModule Lua 화이트리스트 보존 확인
        Assert.IsTrue(assemblies.TryGetValue("UnityEngine.CoreModule", out XElement coreAssembly), "UnityEngine.CoreModule 어셈블리 항목이 필요합니다.");
        var preservedCoreTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement t in coreAssembly.Elements("type"))
        {
            if ((string)t.Attribute("preserve") == "all")
            {
                preservedCoreTypes.Add((string)t.Attribute("fullname"));
            }
        }

        string[] requiredCoreTypes =
        {
            "UnityEngine.Debug", "UnityEngine.Mathf", "UnityEngine.Random",
            "UnityEngine.Vector3", "UnityEngine.Vector2", "UnityEngine.Vector2Int"
        };
        foreach (string coreType in requiredCoreTypes)
        {
            Assert.IsTrue(preservedCoreTypes.Contains(coreType), $"link.xml UnityEngine.CoreModule에 '{coreType}' preserve=\"all\" 누락");
        }

        // 4. GenConfig.LuaCallCSharp에 LuaManager.InitLuaEnv() 노출 타입 동기화 확인
        Type[] requiredLuaCallTypes =
        {
            typeof(UnityEngine.Debug),
            typeof(UnityEngine.Mathf),
            typeof(UnityEngine.Random),
            typeof(UnityEngine.Vector3),
            typeof(UnityEngine.Vector2),
            typeof(UnityEngine.Vector2Int),
            typeof(HazardTargetFaction),
            typeof(NPCUnitController),
        };
        foreach (Type t in requiredLuaCallTypes)
        {
            Assert.IsTrue(GenConfig.LuaCallCSharp.Contains(t), $"GenConfig.LuaCallCSharp에 '{t.FullName}' 누락");
        }
    }

    [Test]
    public void LinkXml_PreservesAllReachableYamlAndSaveSchemaTypesByReflection()
    {
        string linkXmlPath = Path.Combine(Application.dataPath, "link.xml");
        Assert.IsTrue(File.Exists(linkXmlPath), $"Assets/link.xml 파일을 찾을 수 없습니다: {linkXmlPath}");

        XDocument doc = XDocument.Load(linkXmlPath);
        XElement gameAssembly = null;
        foreach (XElement asm in doc.Root.Elements("assembly"))
        {
            if ((string)asm.Attribute("fullname") == "Assembly-CSharp")
            {
                gameAssembly = asm;
                break;
            }
        }
        Assert.IsNotNull(gameAssembly, "Assets/link.xml에 Assembly-CSharp 어셈블리 블록이 필요합니다.");

        var preservedNamespaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement ns in gameAssembly.Elements("namespace"))
        {
            if ((string)ns.Attribute("preserve") == "all")
            {
                string nsName = (string)ns.Attribute("fullname");
                if (!string.IsNullOrEmpty(nsName))
                {
                    preservedNamespaces.Add(nsName);
                }
            }
        }

        var preservedGameTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement t in gameAssembly.Elements("type"))
        {
            if ((string)t.Attribute("preserve") == "all")
            {
                string typeName = (string)t.Attribute("fullname");
                if (!string.IsNullOrEmpty(typeName))
                {
                    preservedGameTypes.Add(typeName);
                }
            }
        }

        Assembly runtimeAssembly = typeof(CardData).Assembly;
        var rootTypes = new List<Type>
        {
            typeof(ModData),
            typeof(KeywordData),
            typeof(WeaponLoreEntry),
            typeof(CardUpgradeOptionData),
            typeof(CardUpgradeRateTableData),
            typeof(AssetData),
            typeof(RewardData),
            typeof(PendingRewardSession),
            typeof(RunSaveData),
            typeof(ExploreMapData),
            typeof(WeaponClassData),
            typeof(LocationTypeData),
            typeof(StatTargetData),
            typeof(CombatVFXPresetData),
            typeof(DamageTypeData)
        };

        Type legacyEnvelope = typeof(SaveSystem).GetNestedType("LegacyRelicNamesV0Envelope", BindingFlags.NonPublic | BindingFlags.Public);
        if (legacyEnvelope != null)
        {
            rootTypes.Add(legacyEnvelope);
        }

        foreach (Type candidate in runtimeAssembly.GetTypes())
        {
            if (candidate == null || candidate.IsAbstract || candidate.IsInterface)
            {
                continue;
            }
            if (typeof(IIdentifiable).IsAssignableFrom(candidate) &&
                !typeof(UnityEngine.Object).IsAssignableFrom(candidate))
            {
                rootTypes.Add(candidate);
            }
        }

        // BFS로 YAML/세이브 루트 DTO에서 도달 가능한 모든 Assembly-CSharp DTO 및 Enum 수집
        var visited = new HashSet<Type>();
        var queue = new Queue<Type>();
        var discoveredGameTypes = new HashSet<Type>();

        void EnqueueTypeGraph(Type rawType)
        {
            if (rawType == null || rawType.IsGenericParameter)
            {
                return;
            }
            if (rawType.IsArray)
            {
                EnqueueTypeGraph(rawType.GetElementType());
                return;
            }
            if (rawType.IsGenericType)
            {
                Type[] genericArgs = rawType.GetGenericArguments();
                for (int i = 0; i < genericArgs.Length; i++)
                {
                    EnqueueTypeGraph(genericArgs[i]);
                }
                Type genericDef = rawType.GetGenericTypeDefinition();
                if (genericDef.Assembly != runtimeAssembly)
                {
                    return;
                }
                rawType = genericDef;
            }
            if (rawType.Assembly != runtimeAssembly)
            {
                return;
            }
            if (rawType.IsInterface ||
                typeof(Delegate).IsAssignableFrom(rawType) ||
                typeof(UnityEngine.Object).IsAssignableFrom(rawType))
            {
                return;
            }
            if (visited.Add(rawType))
            {
                queue.Enqueue(rawType);
            }
        }

        for (int i = 0; i < rootTypes.Count; i++)
        {
            EnqueueTypeGraph(rootTypes[i]);
        }

        const BindingFlags FieldFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        const BindingFlags PropFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly;

        while (queue.Count > 0)
        {
            Type current = queue.Dequeue();
            discoveredGameTypes.Add(current);

            if (current.IsEnum)
            {
                continue;
            }

            if (current.BaseType != null && current.BaseType.Assembly == runtimeAssembly)
            {
                EnqueueTypeGraph(current.BaseType);
            }

            FieldInfo[] fields = current.GetFields(FieldFlags);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (field.IsDefined(typeof(NonSerializedAttribute), inherit: false) ||
                    field.IsDefined(typeof(YamlIgnoreAttribute), inherit: false))
                {
                    continue;
                }
                if (field.IsPublic || field.IsDefined(typeof(SerializeField), inherit: false))
                {
                    EnqueueTypeGraph(field.FieldType);
                }
            }

            PropertyInfo[] props = current.GetProperties(PropFlags);
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo prop = props[i];
                if (!prop.CanWrite || prop.GetIndexParameters().Length > 0)
                {
                    continue;
                }
                if (prop.IsDefined(typeof(YamlIgnoreAttribute), inherit: false))
                {
                    continue;
                }
                EnqueueTypeGraph(prop.PropertyType);
            }
        }

        var missing = new List<string>();
        foreach (Type gameType in discoveredGameTypes)
        {
            string linkerFullName = (gameType.FullName ?? gameType.Name).Replace('+', '/');
            bool isPreserved = preservedGameTypes.Contains(linkerFullName) ||
                (!string.IsNullOrEmpty(gameType.Namespace) && preservedNamespaces.Contains(gameType.Namespace));
            if (!isPreserved)
            {
                missing.Add(linkerFullName);
            }
        }

        missing.Sort(StringComparer.Ordinal);
        if (missing.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Assets/link.xml에서 YAML/세이브 도달 가능 타입 {missing.Count}건이 누락되었습니다:");
            for (int i = 0; i < missing.Count; i++)
            {
                sb.AppendLine($"  <type fullname=\"{missing[i]}\" preserve=\"all\"/>");
            }
            Assert.Fail(sb.ToString());
        }
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{typeof(T).Name}.{fieldName} 정적 필드를 찾을 수 없습니다.");
        field.SetValue(null, value);
    }

    private static void SetStaticAutoProperty<T>(string propertyName, object value)
    {
        FieldInfo backing = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(backing, $"{typeof(T).Name}.{propertyName} 자동 프로퍼티 백킹 필드를 찾을 수 없습니다.");
        backing.SetValue(null, value);
    }

    [Test]
    public void CoreMod_LakeEventAndEraseChoiceGuards_AndAct1BattleYamls_AreValid()
    {
        var errors = new List<string>();
        Dictionary<string, DialogueData> dialogues = LoadYamlDomainStrictly<DialogueData>("Dialogues", d => d.dialogueID, errors);
        Dictionary<string, BattleData> battles = LoadYamlDomainStrictly<BattleData>("Battles", d => d.ID, errors);
        Assert.IsEmpty(errors, "YAML 엄격 역직렬화 오류:\n" + string.Join("\n", errors));

        // 1. Lake_Event_Data: 모든 노드가 startNodeID로부터 도달 가능하며 2번 선택지가 골드 Lua에 연결되어 있어야 함
        Assert.IsTrue(dialogues.TryGetValue("Lake_Event_Data", out DialogueData lakeDialogue),
            "Core 모드에 Lake_Event_Data가 존재해야 합니다.");
        Assert.IsNotNull(lakeDialogue.nodes);

        var nodeMap = new Dictionary<string, DialogueNode>(StringComparer.Ordinal);
        foreach (DialogueNode node in lakeDialogue.nodes)
        {
            if (node != null && !string.IsNullOrEmpty(node.nodeID))
            {
                nodeMap[node.nodeID] = node;
            }
        }

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        if (!string.IsNullOrEmpty(lakeDialogue.startNodeID))
        {
            reachable.Add(lakeDialogue.startNodeID);
            queue.Enqueue(lakeDialogue.startNodeID);
        }

        while (queue.Count > 0)
        {
            string currentId = queue.Dequeue();
            if (!nodeMap.TryGetValue(currentId, out DialogueNode currentNode) || currentNode.choices == null)
            {
                continue;
            }

            foreach (ChoiceData choice in currentNode.choices)
            {
                if (choice != null && !string.IsNullOrEmpty(choice.nextNodeID) && reachable.Add(choice.nextNodeID))
                {
                    queue.Enqueue(choice.nextNodeID);
                }
            }
        }

        foreach (string nodeId in nodeMap.Keys)
        {
            Assert.IsTrue(reachable.Contains(nodeId), $"Lake_Event_Data의 '{nodeId}' 노드가 도달 불가능한 데드 노드입니다.");
        }

        DialogueNode startNode = nodeMap["START"];
        Assert.GreaterOrEqual(startNode.choices.Count, 2);
        Assert.AreEqual("END_PASS_PROCESS", startNode.choices[1].nextNodeID);
        Assert.AreEqual("LakeEvent_PickUpGold", startNode.choices[1].luaScript);

        string choicesDir = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "Scripts", "Choices");
        string pickUpGoldPath = Path.Combine(choicesDir, "LakeEvent_PickUpGold.lua");
        Assert.IsTrue(File.Exists(pickUpGoldPath), "LakeEvent_PickUpGold.lua 파일이 존재해야 합니다.");

        string[] eraseChoices = { "AltarErase_Touch", "LakeEvent_Bath", "Bonfire_Erase" };
        foreach (string scriptKey in eraseChoices)
        {
            string scriptPath = Path.Combine(choicesDir, $"{scriptKey}.lua");
            Assert.IsTrue(File.Exists(scriptPath), $"{scriptKey}.lua 파일이 존재해야 합니다.");
        }

        // 2. 실제 XLua 런타임 호출로 LakeEvent_PickUpGold(골드 +50 및 소비) 및 카드 제거 선택지 0장/1장 가드 검증
        LuaManager luaManager = CreateIsolatedLuaManager();
        Assert.IsTrue(luaManager.LoadChoiceScript(pickUpGoldPath), "LakeEvent_PickUpGold.lua 로드에 성공해야 합니다.");
        foreach (string scriptKey in eraseChoices)
        {
            string scriptPath = Path.Combine(choicesDir, $"{scriptKey}.lua");
            Assert.IsTrue(luaManager.LoadChoiceScript(scriptPath), $"{scriptKey}.lua 로드에 성공해야 합니다.");
        }

        GameObject charGo = new GameObject("TestChoiceGuardChar");
        GameObject gsmGo = new GameObject("TestChoiceGuardGsm");
        GameObject dmGo = new GameObject("TestChoiceGuardDm");
        GameObject interactableGo = new GameObject("TestChoiceGuardInteractable");
        Player testPlayer = null;
        try
        {
            Character playerChar = charGo.AddComponent<Character>();
            InvokePrivateMethod(playerChar, "Awake");
            testPlayer = new Player(playerChar);

            GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
            gsm.player = testPlayer;
            SetStaticAutoProperty<GameSceneManager>("instance", gsm);

            DialogueManager dm = dmGo.AddComponent<DialogueManager>();
            InvokePrivateMethod(dm, "Awake");
            InteractableObject interactable = interactableGo.AddComponent<InteractableObject>();
            typeof(DialogueManager).GetProperty("ActiveInteractable", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SetValue(dm, interactable);

            // 2-1. LakeEvent_PickUpGold: 선택 가능, 설명 반환, 실행 시 골드 +50 및 상호작용 소비
            Assert.IsTrue(luaManager.TryGetChoiceCallbacks("LakeEvent_PickUpGold", out var goldCanSelect, out var goldGetDesc, out var goldExecute, out _));
            Assert.IsNotNull(goldCanSelect);
            Assert.IsNotNull(goldGetDesc);
            Assert.IsNotNull(goldExecute);
            Assert.IsTrue(goldCanSelect(dm), "LakeEvent_PickUpGold.CanSelect(dm)는 true여야 합니다.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(goldGetDesc(dm)), "LakeEvent_PickUpGold.GetDescription(dm)는 설명을 반환해야 합니다.");
            Assert.AreEqual(0, testPlayer.playerStat.InGameCurrencyGold);
            Assert.IsFalse(interactable.IsUsed);

            goldExecute(dm);

            Assert.AreEqual(50, testPlayer.playerStat.InGameCurrencyGold, "LakeEvent_PickUpGold.ExecuteChoice(dm)는 골드 50을 지급해야 합니다.");
            Assert.IsTrue(interactable.IsUsed, "LakeEvent_PickUpGold.ExecuteChoice(dm)는 활성 상호작용 오브젝트를 소비 처리해야 합니다.");

            // 2-2. 카드 제거 선택지 3종: 덱 0장 시 CanSelect == false & 경고 설명, 덱 1장 시 CanSelect == true & 일반 설명
            foreach (string scriptKey in eraseChoices)
            {
                Assert.IsTrue(luaManager.TryGetChoiceCallbacks(scriptKey, out var canSelect, out var getDesc, out _, out _),
                    $"{scriptKey} 콜백 조회에 실패했습니다.");
                Assert.IsNotNull(canSelect);
                Assert.IsNotNull(getDesc);

                Assert.IsFalse(canSelect(dm), $"덱 0장일 때 {scriptKey}.CanSelect(dm)는 false여야 합니다.");
                string emptyDesc = getDesc(dm);
                Assert.AreEqual("제거할 카드가 없습니다.", emptyDesc, $"덱 0장일 때 {scriptKey}.GetDescription(dm)가 안내 문구를 반환해야 합니다.");
            }

            testPlayer.deck.AddCard(new Card(
                new CardData { cardName = "Test_Choice_Dummy_Card", displayName = "더미 카드", stamina = 1 },
                testPlayer.character,
                null,
                0,
                bindCharacterEvents: false));

            foreach (string scriptKey in eraseChoices)
            {
                Assert.IsTrue(luaManager.TryGetChoiceCallbacks(scriptKey, out var canSelect, out var getDesc, out _, out _));
                Assert.IsTrue(canSelect(dm), $"덱 1장일 때 {scriptKey}.CanSelect(dm)는 true여야 합니다.");
                string readyDesc = getDesc(dm);
                Assert.IsFalse(string.IsNullOrWhiteSpace(readyDesc));
                Assert.AreNotEqual("제거할 카드가 없습니다.", readyDesc, $"덱 1장일 때 {scriptKey}.GetDescription(dm)는 정상 설명을 반환해야 합니다.");
            }
        }
        finally
        {
            SetStaticAutoProperty<DialogueManager>("Instance", null);
            SetStaticAutoProperty<GameSceneManager>("instance", null);
            testPlayer?.Dispose();
            UnityEngine.Object.DestroyImmediate(interactableGo);
            UnityEngine.Object.DestroyImmediate(dmGo);
            UnityEngine.Object.DestroyImmediate(gsmGo);
            UnityEngine.Object.DestroyImmediate(charGo);
        }

        // 3. Act 1 기본 전투 YAML은 기본 보상 공식과 중복되는 rewards 블록을 갖지 않아야 함
        string[] act1Battles =
        {
            "Act1_Battle_Early_A", "Act1_Battle_Early_B", "Act1_Battle_Late_C", "Act1_Battle_Late_D",
            "Act1_Elite_A", "Act1_Elite_B", "Act1_Boss_Centaur"
        };
        foreach (string battleId in act1Battles)
        {
            Assert.IsTrue(battles.TryGetValue(battleId, out BattleData battle),
                $"Core 모드에 {battleId}가 로드되어야 합니다.");
            Assert.IsTrue(battle.rewards == null || battle.rewards.Count == 0,
                $"{battleId}는 기본 조우 보상과 중복되는 rewards 블록을 비워 두어야 합니다.");
        }
    }
}
