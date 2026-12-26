using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using CardTypes;
using GameItem.Types;
using NUnit.Framework;
using Project109.ModContentEditor.Core.Dialogue;
using Project109.ModContentEditor.Core.IO;
using Project109.ModContentEditor.Core.Preview;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.Core.Yaml;
using Project109.ModContentEditor.UI.Controllers;
using Project109.ModContentEditor.UI.Controls;
using Project109.ModContentEditor.Unity;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.Tests.Editor
{
    [TestFixture]
    public sealed class ModContentEditorTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly List<string> _tempDirs = new List<string>();
        private YamlDotNetDocumentStore _store;

        private static string CoreModRoot => Path.Combine(Application.streamingAssetsPath, "Mods", "Core");

        [SetUp]
        public void SetUp()
        {
            _store = new YamlDotNetDocumentStore();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _tempDirs.Count - 1; i >= 0; i--)
            {
                string dir = _tempDirs[i];
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                    catch
                    {
                        // 테스트 임시 폴더 정리 실패 무시
                    }
                }
            }
            _tempDirs.Clear();
        }

        // =====================================================================
        // 1. Core 전체 YAML 라운드트립 무손실 & public field 보존 테스트
        // =====================================================================
        [Test]
        public void CoreCards_RoundTrip_PreservesAllFieldsAndPublicEffectAreaFields()
        {
            string cardsDir = Path.Combine(CoreModRoot, "YAML", "Cards");
            string[] files = Directory.GetFiles(cardsDir, "*.yaml", SearchOption.AllDirectories);
            Assert.Greater(files.Length, 0, "Core Cards YAML 파일이 존재해야 합니다.");

            var diffs = new List<string>();
            foreach (string file in files)
            {
                string raw = File.ReadAllText(file, Utf8NoBom);
                CardData original = _store.Deserialize<CardData>(raw);
                string serialized = _store.Serialize(original);
                CardData roundTripped = _store.Deserialize<CardData>(serialized);

                CompareCards(Path.GetFileName(file), original, roundTripped, diffs);
            }

            Assert.IsEmpty(diffs, "Core Cards 라운드트립 불일치:\n" + string.Join("\n", diffs));
        }

        [Test]
        public void CoreEnemies_RoundTrip_PreservesAllFieldsAndPublicCharacterStatFields()
        {
            string enemiesDir = Path.Combine(CoreModRoot, "YAML", "Enemies");
            string[] files = Directory.GetFiles(enemiesDir, "*.yaml", SearchOption.AllDirectories);
            Assert.Greater(files.Length, 0, "Core Enemies YAML 파일이 존재해야 합니다.");

            var diffs = new List<string>();
            foreach (string file in files)
            {
                string raw = File.ReadAllText(file, Utf8NoBom);
                NPCUnitData original = _store.Deserialize<NPCUnitData>(raw);
                string serialized = _store.Serialize(original);
                NPCUnitData roundTripped = _store.Deserialize<NPCUnitData>(serialized);

                CompareUnits(Path.GetFileName(file), original, roundTripped, diffs);
            }

            Assert.IsEmpty(diffs, "Core Enemies 라운드트립 불일치:\n" + string.Join("\n", diffs));
        }

        [Test]
        public void PostDeserializeNormalize_SpecialUpgradeWithoutTier_SetsUniqueAndSignature()
        {
            const string yaml = @"cardName: ""테스트카드""
cardType: ""Attack""
targetType: ""SingleEnemy""
targetMinDistance: 1
targetMaxDistance: 1
rarity: ""Common""
obtainSource: ""Standard""
stamina: 30
description: ""피해 {damage}""
baseValues:
  damage: 10
specialUpgrades:
  - upgradeId: ""sig_test""
    displayName: ""서명 강화""
    valueDeltas:
      damage: 5
";
            CardData card = _store.Deserialize<CardData>(yaml);
            Assert.IsNotNull(card.specialUpgrades);
            Assert.AreEqual(1, card.specialUpgrades.Count);
            Assert.AreEqual(CardUpgradeTier.Unique, card.specialUpgrades[0].tier);
            Assert.IsTrue(card.specialUpgrades[0].IsCardSignature);
        }

        // =====================================================================
        // 2. 비-0 초기값 보존, IIdentifiable.ID 미출력 및 Key/Value 쿼팅 테스트
        // =====================================================================
        [Test]
        public void NonZeroDefaults_Preserved_AndGetterOnlyIdOmitted_AndQuotingContextCorrect()
        {
            CardData card = CardTabClassifier.CreateNewPlayerCard("테스트_초기값");
            card.allowDuplicateTarget = false; // 기본 true -> false 보존 확인
            card.targetCount = 2;              // 기본 1 -> 2 보존 확인
            card.minTargetCount = 2;           // 기본 1 -> 2 보존 확인
            card.vfxColor = "#9333EA";
            card.baseValues["damage"] = 10f;
            card.baseValues["zeroKey"] = 0f;   // 딕셔너리 0 값 보존 확인
            card.additionalEffectAreaList.Add(new EffectArea
            {
                areaType = "Pattern",
                pattern = new List<string> { "0, 0", "1, 0" }
            });
            card.specialUpgrades.Add(new CardUpgradeOptionData
            {
                upgradeId = "sig_maxdist_zero",
                maxBaseMaxDistance = 0,          // 기본 -1 -> 0 보존 확인
                costDiscountPercentStep = 0.1f,  // 기본 0.05 -> 0.1 보존 확인
                costDiscountSnapUnit = 1,        // 기본 5 -> 1 보존 확인
                tier = CardUpgradeTier.Unique,
                IsCardSignature = true
            });

            string yaml = _store.Serialize(card);
            Assert.IsFalse(Regex.IsMatch(yaml, @"(?m)^id\s*:"), "getter-only IIdentifiable.ID는 출력되면 안 됩니다.");
            Assert.IsTrue(yaml.Contains("allowDuplicateTarget: false"), "allowDuplicateTarget: false가 보존되어야 합니다.");
            Assert.IsTrue(yaml.Contains("targetCount: 2"), "targetCount: 2가 보존되어야 합니다.");
            Assert.IsTrue(yaml.Contains("damage: 10"), "baseValues 키(damage:)는 Plain 스타일이어야 합니다.");
            Assert.IsTrue(yaml.Contains("zeroKey: 0"), "딕셔너리의 0 엔트리는 보존되어야 합니다.");
            Assert.IsTrue(yaml.Contains("vfxColor: \"#9333EA\""), "vfxColor는 DoubleQuoted여야 합니다.");
            Assert.IsTrue(yaml.Contains("- \"0, 0\""), "Pattern 오프셋 문자열은 DoubleQuoted여야 합니다.");
            Assert.IsTrue(yaml.Contains("maxBaseMaxDistance: 0"), "maxBaseMaxDistance: 0이 보존되어야 합니다.");

            CardData rt = _store.Deserialize<CardData>(yaml);
            Assert.IsFalse(rt.allowDuplicateTarget);
            Assert.AreEqual(2, rt.targetCount);
            Assert.AreEqual(0f, rt.baseValues["zeroKey"]);
            Assert.AreEqual("#9333EA", rt.vfxColor);
            Assert.AreEqual(0, rt.specialUpgrades[0].maxBaseMaxDistance);

            NPCUnitData unit = CardTabClassifier.CreateNewUnit("TestUnit_NonZero");
            unit.hasATBTurn = false;                 // 기본 true -> false 보존
            unit.threatCost = 0;                     // 기본 1 -> 0 보존
            unit.phase2HealthRatioThreshold = 0.3f;  // 기본 0.5 -> 0.3 보존

            string unitYaml = _store.Serialize(unit);
            Assert.IsFalse(Regex.IsMatch(unitYaml, @"(?m)^id\s*:"), "NPCUnitData getter-only ID는 출력되면 안 됩니다.");
            Assert.IsTrue(unitYaml.Contains("hasATBTurn: false"));
            Assert.IsTrue(unitYaml.Contains("threatCost: 0"));

            NPCUnitData unitRt = _store.Deserialize<NPCUnitData>(unitYaml);
            Assert.IsFalse(unitRt.hasATBTurn);
            Assert.AreEqual(0, unitRt.threatCost);
            Assert.AreEqual(0.3f, unitRt.phase2HealthRatioThreshold, 0.001f);
        }

        // =====================================================================
        // 3. 다중 모드 오버라이드, 다국어 키 감지 및 Dirty 개별 저장 테스트
        // =====================================================================
        [Test]
        public void MultiMod_OverrideMetadata_LocalizationDetection_AndSaveModifiedOnly()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            string modsDir = Path.Combine(root, "mods");
            string modADir = Path.Combine(modsDir, "ModA");
            string modBDir = Path.Combine(modsDir, "ModB");

            var fs = new LocalModFileSystem();
            var repo = new ModWorkspaceRepository(fs, _store);

            // Core 카드 2장 + Localization
            CardData card1 = CardTabClassifier.CreateNewPlayerCard("Card1");
            card1.description = "원본1";
            CardData card2 = CardTabClassifier.CreateNewPlayerCard("Card2");
            card2.description = "원본2";
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "Card1.yaml"), card1);
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "Card2.yaml"), card2);
            fs.WriteAllText(Path.Combine(coreDir, "Localization", "ko.yaml"), "Card1.name: \"번역된 카드1\"\nCard1.desc: \"번역 설명\"\n");

            // ModA: Card1 오버라이드 + ModAOnly 생성
            CardData card1A = CardTabClassifier.CreateNewPlayerCard("Card1");
            card1A.description = "ModA 오버라이드";
            CardData modAOnly = CardTabClassifier.CreateNewPlayerCard("ModAOnly");
            _store.Save(fs, Path.Combine(modADir, "YAML", "Cards", "Card1.yaml"), card1A);
            _store.Save(fs, Path.Combine(modADir, "YAML", "Cards", "ModAOnly.yaml"), modAOnly);

            // ModB: Card1 재오버라이드 (ModA를 Shadow)
            CardData card1B = CardTabClassifier.CreateNewPlayerCard("Card1");
            card1B.description = "ModB 최종";
            _store.Save(fs, Path.Combine(modBDir, "YAML", "Cards", "Card1.yaml"), card1B);

            repo.LoadAll(coreDir, modsDir, preferredActiveModId: "ModA");

            CollectionAssert.AreEqual(new[] { "Core", "ModA", "ModB" }, repo.Layers.Select(l => l.ModId).ToList());

            var modACards = repo.GetCardsForActiveMod(includeInheritedLowerLayers: true);
            ModRecord<CardData> recCard1A = modACards.First(r => r.Id == "Card1");
            ModRecord<CardData> recModAOnly = modACards.First(r => r.Id == "ModAOnly");
            ModRecord<CardData> recCard2Core = modACards.First(r => r.Id == "Card2");

            Assert.AreEqual(ModOverrideState.Shadowed, recCard1A.OverrideMetadata.State);
            Assert.AreEqual("ModB", recCard1A.OverrideMetadata.ShadowedByMod);
            Assert.IsTrue(recCard1A.OverrideMetadata.HasLocalizedNameKey);
            Assert.IsTrue(recCard1A.OverrideMetadata.HasLocalizedDescKey);

            Assert.AreEqual(ModOverrideState.ModOnly, recModAOnly.OverrideMetadata.State);
            Assert.AreEqual(ModOverrideState.Core, recCard2Core.OverrideMetadata.State);

            repo.SetActiveMod("ModB");
            ModRecord<CardData> recCard1B = repo.GetCardsForActiveMod(includeInheritedLowerLayers: false).First(r => r.Id == "Card1");
            Assert.AreEqual(ModOverrideState.Override, recCard1B.OverrideMetadata.State);

            // SaveModifiedOnly: 무수정 파일(Card2.yaml) 타임스탬프 불변 확인
            string untouchedPath = Path.Combine(coreDir, "YAML", "Cards", "Card2.yaml");
            DateTime oldTime = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(untouchedPath, oldTime);

            recCard1B.Data.stamina = 45;
            recCard1B.RefreshDirtyState(_store);
            Assert.IsTrue(recCard1B.IsDirty);

            int saved = repo.SaveModifiedOnly();
            Assert.AreEqual(1, saved);
            Assert.AreEqual(oldTime, File.GetLastWriteTimeUtc(untouchedPath));
        }

        // =====================================================================
        // 4. 경로 정규화, 검증, 참조 스캔 & 대소문자 Rename 테스트
        // =====================================================================
        [Test]
        public void TryToAssetDatabasePath_NormalizesSlashesAndRejectsSiblingBackupFolder()
        {
            string dataPath = @"C:\Work\Project109\Assets";

            Assert.IsTrue(UnityModEnvironment.TryToAssetDatabasePath(
                @"c:/work/project109/assets/StreamingAssets\Mods\Core\YAML\Cards\A.yaml",
                dataPath,
                out string assetPath));
            Assert.AreEqual("Assets/StreamingAssets/Mods/Core/YAML/Cards/A.yaml", assetPath);

            Assert.IsFalse(UnityModEnvironment.TryToAssetDatabasePath(
                @"C:\Work\Project109\Assets_Backup\A.yaml",
                dataPath,
                out _),
                "Assets_Backup 형제 폴더를 Assets/로 오탐하면 안 됩니다.");
        }

        [Test]
        public void Validator_ChecksRarityZero_TagCoreVsUser_Vfx_Pattern_AndFilenameMismatch()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            string modsDir = Path.Combine(root, "mods");
            string userDir = Path.Combine(modsDir, "UserMod");

            var fs = new LocalModFileSystem();
            fs.EnsureDirectory(Path.Combine(coreDir, "Scripts", "CardTags"));
            fs.WriteAllText(Path.Combine(coreDir, "Scripts", "CardTags", "Exhaust.lua"), "return {}");

            CardData coreCard = CardTabClassifier.CreateNewPlayerCard("CoreCard");
            coreCard.rarity = (CardRarity)0;
            coreCard.vfxPreset = "InvalidPreset";
            coreCard.vfxColor = "not-a-color";
            coreCard.defaultTags.Add("CustomMarkerTag");
            coreCard.additionalEffectAreaList.Add(new EffectArea
            {
                areaType = "Pattern",
                pattern = new List<string> { "bad_pair" }
            });
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "DifferentFileName.yaml"), coreCard);

            CardData userCard = CardTabClassifier.CreateNewPlayerCard("UserCard");
            userCard.defaultTags.Add("CustomMarkerTag");
            _store.Save(fs, Path.Combine(userDir, "YAML", "Cards", "UserCard.yaml"), userCard);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreDir, modsDir, "Core");
            var validator = new ModContentValidator(repo);

            ModRecord<CardData> coreRec = repo.GetAllCardRecordsInMod("Core").First();
            List<ValidationIssue> coreIssues = validator.ValidateCard(coreRec);

            Assert.IsTrue(coreIssues.Any(i => i.Code == "RARITY_INVALID" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(coreIssues.Any(i => i.Code == "VFX_PRESET_INVALID" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(coreIssues.Any(i => i.Code == "VFX_COLOR_INVALID" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(coreIssues.Any(i => i.Code == "PATTERN_SYNTAX_INVALID" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(coreIssues.Any(i => i.Code == "FILENAME_MISMATCH" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(coreIssues.Any(i => i.Code == "TAG_MISSING" && i.Severity == ValidationSeverity.Error));

            ModRecord<CardData> userRec = repo.GetAllCardRecordsInMod("UserMod").First();
            List<ValidationIssue> userIssues = validator.ValidateCard(userRec);
            Assert.IsTrue(userIssues.Any(i => i.Code == "TAG_MISSING" && i.Severity == ValidationSeverity.Warning),
                "유저 모드에서는 미존재 태그가 Warning이어야 합니다.");
        }

        [Test]
        public void ReferenceScanner_And_RenameService_CaseOnlyAndDuplicateGuard()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            var fs = new LocalModFileSystem();

            CardData card = CardTabClassifier.CreateNewPlayerCard("foo");
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "foo.yaml"), card);
            fs.WriteAllText(Path.Combine(coreDir, "Scripts", "Cards", "foo.lua"), "local card = {}\nreturn card\n");
            fs.WriteAllText(Path.Combine(coreDir, "YAML", "StarterKits", "kit.yaml"), "startCards:\n  - \"foo\"\n");
            fs.WriteAllText(Path.Combine(coreDir, "YAML", "CardUpgrades", "upg.yaml"), "excludeCardIds:\n  - \"foo\"\n");
            fs.WriteAllText(Path.Combine(coreDir, "YAML", "Interactables", "chest.yaml"), "rewardData:\n  rewards:\n    - referenceID: \"foo\"\n");
            fs.WriteAllText(Path.Combine(coreDir, "YAML", "Battles", "b1.yaml"), "monsterNames:\n  - \"Goblin\"\nrequiredMonsters:\n  - \"Goblin\"\n");

            CardData other = CardTabClassifier.CreateNewPlayerCard("bar");
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "bar.yaml"), other);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreDir, Path.Combine(root, "mods"), "Core");

            var scanner = new ModReferenceScanner(repo);
            var cardHits = scanner.ScanCardReferences("foo");
            Assert.IsTrue(cardHits.Any(h => h.Category == "YAML/StarterKits"));
            Assert.IsTrue(cardHits.Any(h => h.Category == "YAML/CardUpgrades"));
            Assert.IsTrue(cardHits.Any(h => h.Category == "YAML/Interactables"));

            var battleRefs = scanner.FindBattlesReferencingUnit("Goblin");
            Assert.AreEqual(1, battleRefs.Count);
            Assert.IsTrue(battleRefs[0].InMonsterNames);
            Assert.IsTrue(battleRefs[0].InRequiredMonsters);

            var renameService = new ModIdRenameService(repo);
            ModRecord<CardData> fooRec = repo.GetAllCardRecordsInMod("Core").First(r => r.Id == "foo");

            // 중복 ID 차단
            RenameResult dupRes = renameService.RenameCard(fooRec, new RenameRequest { IsCard = true, ModId = "Core", OldId = "foo", NewId = "BAR" });
            Assert.IsFalse(dupRes.Success);

            // Windows 대소문자 단독 리네임 (foo -> Foo)
            RenameResult caseRes = renameService.RenameCard(fooRec, new RenameRequest { IsCard = true, ModId = "Core", OldId = "foo", NewId = "Foo", RenameCompanionLua = true });
            Assert.IsTrue(caseRes.Success, caseRes.ErrorMessage);
            Assert.AreEqual("Foo", fooRec.Id);
            Assert.AreEqual("Foo", Path.GetFileNameWithoutExtension(fooRec.FilePath));
        }

        // =====================================================================
        // 5. CardUpgrades 동적 % 구간 진단 & Hex AoE 8종(AoE vs LoS) 테스트
        // =====================================================================
        [Test]
        public void CardUpgradePreviewService_ClassifiesAlways_Partial_AndIneffective()
        {
            CardData card = CardTabClassifier.CreateNewPlayerCard("소형타격");
            card.baseValues["damage"] = 3f; // 3 * 1.25=3.75(floor 3), 3 * 1.35=4.05(floor 4) -> 부분 출현!

            var alwaysOpt = new CardUpgradeOptionData
            {
                upgradeId = "always_flat",
                tier = CardUpgradeTier.Common,
                valueDeltas = new Dictionary<string, float> { { "damage", 2f } }
            };

            var partialOpt = new CardUpgradeOptionData
            {
                upgradeId = "partial_pct",
                tier = CardUpgradeTier.Common,
                percentTargetKeys = new List<string> { "damage" },
                dynamicPercentMin = 0.25f,
                dynamicPercentMax = 0.40f,
                dynamicPercentStep = 0.05f
            };

            var ineffectiveOpt = new CardUpgradeOptionData
            {
                upgradeId = "ineffective_pct",
                tier = CardUpgradeTier.Common,
                percentTargetKeys = new List<string> { "damage" },
                dynamicPercentMin = 0.10f,
                dynamicPercentMax = 0.20f,
                dynamicPercentStep = 0.05f
            };

            var dAlways = CardUpgradePreviewService.EvaluateOption(card, alwaysOpt, false);
            var dPartial = CardUpgradePreviewService.EvaluateOption(card, partialOpt, false);
            var dIneff = CardUpgradePreviewService.EvaluateOption(card, ineffectiveOpt, false);

            Assert.AreEqual(UpgradeEligibilityState.AlwaysEligible, dAlways.State);
            Assert.AreEqual(UpgradeEligibilityState.PartialRangeEligible, dPartial.State);
            Assert.AreEqual(2, dPartial.ValidStepCount); // 0.35, 0.40
            Assert.AreEqual(4, dPartial.TotalStepCount); // 0.25, 0.30, 0.35, 0.40
            Assert.AreEqual(UpgradeEligibilityState.IneffectiveAfterFloor, dIneff.State);
        }

        [Test]
        public void CardUpgradePreviewService_SharesDeduplicationRuleWithRuntime_ReportsDistinctOutcomeCount()
        {
            CardData card = CardTabClassifier.CreateNewPlayerCard("피해9타격");
            card.baseValues["damage"] = 9f;

            var multiOpt = new CardUpgradeOptionData
            {
                upgradeId = "dmg_pct_wide",
                tier = CardUpgradeTier.Common,
                percentTargetKeys = new List<string> { "damage" },
                dynamicPercentMin = 0.25f,
                dynamicPercentMax = 0.45f,
                dynamicPercentStep = 0.05f
            };

            var sameFloorOpt = new CardUpgradeOptionData
            {
                upgradeId = "dmg_pct_same",
                tier = CardUpgradeTier.Common,
                percentTargetKeys = new List<string> { "damage" },
                dynamicPercentMin = 0.25f,
                dynamicPercentMax = 0.30f,
                dynamicPercentStep = 0.05f
            };

            UpgradeMatchDiagnosis dMulti = CardUpgradePreviewService.EvaluateOption(card, multiOpt, false);
            UpgradeMatchDiagnosis dSame = CardUpgradePreviewService.EvaluateOption(card, sameFloorOpt, false);

            Assert.AreEqual(5, dMulti.TotalStepCount);
            Assert.AreEqual(5, dMulti.ValidStepCount);
            Assert.AreEqual(3, dMulti.DistinctOutcomeCount); // 11, 12, 13
            CollectionAssert.AreEqual(multiOpt.CollectDistinctValidRatios(card), dMulti.DistinctOutcomeRatios);
            CollectionAssert.AreEqual(new[] { 0.25f, 0.35f, 0.45f }, dMulti.DistinctOutcomeRatios);
            StringAssert.Contains("고유 3종", dMulti.GetStateBadgeText());

            Assert.AreEqual(2, dSame.TotalStepCount);
            Assert.AreEqual(2, dSame.ValidStepCount);
            Assert.AreEqual(1, dSame.DistinctOutcomeCount); // 11
            CollectionAssert.AreEqual(sameFloorOpt.CollectDistinctValidRatios(card), dSame.DistinctOutcomeRatios);
            CollectionAssert.AreEqual(new[] { 0.25f }, dSame.DistinctOutcomeRatios);
            StringAssert.Contains("고유 1종", dSame.GetStateBadgeText());

            // damage = 3 (0.25->3, 0.30->3, 0.35->4, 0.40->4) -> Valid 2, Distinct 1
            CardData smallCard = CardTabClassifier.CreateNewPlayerCard("피해3타격");
            smallCard.baseValues["damage"] = 3f;
            UpgradeMatchDiagnosis dSmall = CardUpgradePreviewService.EvaluateOption(smallCard, multiOpt, false);
            Assert.AreEqual(UpgradeEligibilityState.PartialRangeEligible, dSmall.State);
            Assert.AreEqual(3, dSmall.ValidStepCount); // 0.35, 0.40, 0.45 -> all floor 4
            Assert.AreEqual(1, dSmall.DistinctOutcomeCount);
            StringAssert.Contains("고유 1종", dSmall.GetStateBadgeText());
        }

        [Test]
        public void HexAoEPreviewCalculator_SeparatesLoS_AreaSelfFallback_AllShapes_AndNoWarningOnInvalidPattern()
        {
            var grid = new Vector2Int(9, 9);
            var caster = new Vector2Int(4, 4);

            // 단일 원거리 카드: AoETiles={target}, LoSTiles=중간 사선 경로
            CardData rangedSingle = CardTabClassifier.CreateNewPlayerCard("원거리화살");
            rangedSingle.targetType = "SingleEnemy";
            rangedSingle.targetMinDistance = 1;
            rangedSingle.targetMaxDistance = 4;
            var target = new Vector2Int(7, 4);

            HexAoEPreviewResult singleRes = HexAoEPreviewCalculator.Calculate(rangedSingle, grid, caster, target, LookDirection.East);
            Assert.AreEqual(1, singleRes.AoETiles.Count);
            Assert.IsTrue(singleRes.AoETiles.Contains(target));
            Assert.GreaterOrEqual(singleRes.LoSTiles.Count, 2);
            Assert.IsFalse(singleRes.LoSTiles.Contains(target));

            // AreaSelf 빈 리스트 폴백
            CardData areaSelf = CardTabClassifier.CreateNewPlayerCard("주변파동");
            areaSelf.targetType = "AreaSelf";
            areaSelf.targetMinDistance = 1;
            areaSelf.targetMaxDistance = 1;
            HexAoEPreviewResult selfRes = HexAoEPreviewCalculator.Calculate(areaSelf, grid, caster, caster, LookDirection.East);
            Assert.AreEqual(6, selfRes.AoETiles.Count);

            // 표준 8종 + WholeMap 계산 확인
            string[] shapes = { "Single", "HexFill", "HexRing", "HexCone", "DirectionalLine", "HexCross", "HexTri", "WholeMap", "Pattern" };
            foreach (string shape in shapes)
            {
                CardData c = CardTabClassifier.CreateNewPlayerCard("shape_" + shape);
                c.targetType = "Directional";
                c.targetMinDistance = 1;
                c.targetMaxDistance = 2;
                c.additionalEffectAreaList.Add(new EffectArea
                {
                    areaType = shape,
                    distance = 2,
                    width = 1,
                    pattern = shape == "Pattern" ? new List<string> { "1, 0", "2, 0" } : null
                });
                HexAoEPreviewResult r = HexAoEPreviewCalculator.Calculate(c, grid, caster, caster, LookDirection.NorthEast);
                Assert.Greater(r.AoETiles.Count, 0, $"도형 '{shape}'는 최소 1타일 이상 계산되어야 합니다.");
            }

            // 잘못된 Pattern은 콘솔 경고 없이 InvalidPatternEntries로 분리
            CardData badPattern = CardTabClassifier.CreateNewPlayerCard("bad_pat");
            badPattern.targetType = "Directional";
            badPattern.additionalEffectAreaList.Add(new EffectArea
            {
                areaType = "Pattern",
                pattern = new List<string> { "1, 0", "invalid_entry" }
            });
            HexAoEPreviewResult badRes = HexAoEPreviewCalculator.Calculate(badPattern, grid, caster, caster, LookDirection.East);
            Assert.AreEqual(1, badRes.InvalidPatternEntries.Count);
            Assert.AreEqual("invalid_entry", badRes.InvalidPatternEntries[0]);
            Assert.AreEqual(1, badRes.AoETiles.Count);
        }

        // =====================================================================
        // 6. Portable 계층 경계 회귀 테스트
        // =====================================================================
        [Test]
        public void CoreLayer_HasZeroReferencesToUnityEditor_UpperLayers_OrL3Singletons()
        {
            string coreSourceDir = Path.Combine(Application.dataPath, "Editor", "ModContentEditor", "Core");
            Assert.IsTrue(Directory.Exists(coreSourceDir));

            string[] csFiles = Directory.GetFiles(coreSourceDir, "*.cs", SearchOption.AllDirectories);
            Assert.Greater(csFiles.Length, 0);

            string[] forbiddenPatterns =
            {
                @"\busing\s+UnityEditor\b",
                @"\bUnityEditor\.",
                @"\bUnityEditorInternal\b",
                @"\bProject109\.ModContentEditor\.Unity\b",
                @"\bProject109\.ModContentEditor\.UI\b",
                @"\bModLoader\.",
                @"\bLocalizationManager\.",
                @"\bCardUpgradePreviewFormatter\."
            };

            var violations = new List<string>();
            foreach (string file in csFiles)
            {
                string[] lines = File.ReadAllLines(file, Utf8NoBom);
                for (int i = 0; i < lines.Length; i++)
                {
                    string code = lines[i];
                    int commentIdx = code.IndexOf("//", StringComparison.Ordinal);
                    if (commentIdx >= 0) code = code.Substring(0, commentIdx);

                    foreach (string pat in forbiddenPatterns)
                    {
                        if (Regex.IsMatch(code, pat))
                        {
                            violations.Add($"{Path.GetFileName(file)}:{i + 1} matches /{pat}/ -> {lines[i].Trim()}");
                        }
                    }
                }
            }

            Assert.IsEmpty(violations, "Core 계층 경계 위반:\n" + string.Join("\n", violations));
        }

        // =====================================================================
        // 7. 카드 목록 다중 필터/리셋, 섹션 순서 및 적 카드 탭 UI 숨김 테스트
        // =====================================================================
        [Test]
        public void CardListFilter_CombinesAllCriteria_AndReset_AndIgnoresPlayerFiltersForEnemyTab()
        {
            CardData swordRareAttack = CardTabClassifier.CreateNewPlayerCard("검술_섬광");
            swordRareAttack.displayName = "섬광 베기";
            swordRareAttack.weaponClasses = new List<WeaponClass> { WeaponClass.Sword };
            swordRareAttack.rarity = CardRarity.Rare;
            swordRareAttack.cardType = "Attack";
            swordRareAttack.obtainSource = ItemObtainSource.TestOnly;

            CardData commonSkillEmpty = CardTabClassifier.CreateNewPlayerCard("공용_방어");
            commonSkillEmpty.weaponClasses = new List<WeaponClass>(); // 빈 리스트 = Common
            commonSkillEmpty.rarity = CardRarity.Common;
            commonSkillEmpty.cardType = "Skill";
            commonSkillEmpty.obtainSource = ItemObtainSource.Standard;

            CardData commonAttackExplicit = CardTabClassifier.CreateNewPlayerCard("공용_타격");
            commonAttackExplicit.weaponClasses = new List<WeaponClass> { WeaponClass.Common };
            commonAttackExplicit.rarity = CardRarity.Rare;
            commonAttackExplicit.cardType = "Attack";
            commonAttackExplicit.obtainSource = ItemObtainSource.Standard;

            CardData enemyCard = CardTabClassifier.CreateNewEnemyCard("돌진");
            enemyCard.displayName = "고블린 돌진";
            enemyCard.weaponClasses = new List<WeaponClass> { WeaponClass.Bow };
            enemyCard.rarity = CardRarity.Unique;
            enemyCard.cardType = "Skill";

            var recSword = new ModRecord<CardData>(swordRareAttack.cardName, "Core", "", swordRareAttack, "", DateTime.UtcNow);
            recSword.MarkDirty();
            var recCommonEmpty = new ModRecord<CardData>(commonSkillEmpty.cardName, "Core", "", commonSkillEmpty, "", DateTime.UtcNow);
            var recCommonExplicit = new ModRecord<CardData>(commonAttackExplicit.cardName, "Core", "", commonAttackExplicit, "", DateTime.UtcNow);
            var recEnemy = new ModRecord<CardData>(enemyCard.cardName, "Core", "", enemyCard, "", DateTime.UtcNow);

            var enemyRefs = new HashSet<string>();
            var state = new CardListFilterState();

            // 기본 상태: TestOnly 플레이어 카드는 제외, 일반 플레이어 카드만 통과
            Assert.IsFalse(CardListFilter.MatchesCard(recSword, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsTrue(CardListFilter.MatchesCard(recCommonEmpty, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsTrue(CardListFilter.MatchesCard(recCommonExplicit, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsFalse(state.HasAnyFilter(includePlayerCardFilters: true));

            // AND 조합: 검색어 + TestOnly + DirtyOnly + WeaponClass + Rarity + CardType
            state.SearchQuery = "섬광";
            state.ShowTestOnly = true;
            state.DirtyOnly = true;
            state.WeaponClassFilter = WeaponClass.Sword;
            state.RarityFilter = CardRarity.Rare;
            state.CardTypeFilter = "Attack";
            Assert.IsTrue(state.HasAnyFilter(includePlayerCardFilters: true));
            Assert.IsTrue(CardListFilter.MatchesCard(recSword, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsFalse(CardListFilter.MatchesCard(recCommonEmpty, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsFalse(CardListFilter.MatchesCard(recCommonExplicit, CardEditorTabKind.PlayerCard, enemyRefs, state));

            // 하나라도 불일치하면 제외 (Rarity 불일치)
            state.RarityFilter = CardRarity.Common;
            Assert.IsFalse(CardListFilter.MatchesCard(recSword, CardEditorTabKind.PlayerCard, enemyRefs, state));

            // WeaponClass.Common 필터: 빈 리스트 & 명시적 Common만 매칭, Sword는 제외
            state.Reset();
            Assert.IsFalse(state.HasAnyFilter(includePlayerCardFilters: true));
            state.WeaponClassFilter = WeaponClass.Common;
            Assert.IsTrue(CardListFilter.MatchesCard(recCommonEmpty, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsTrue(CardListFilter.MatchesCard(recCommonExplicit, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsFalse(CardListFilter.MatchesCard(recSword, CardEditorTabKind.PlayerCard, enemyRefs, state));

            // WeaponClass.Sword 필터: Sword 명시 카드만 매칭, Common 제외
            state.ShowTestOnly = true;
            state.WeaponClassFilter = WeaponClass.Sword;
            Assert.IsTrue(CardListFilter.MatchesCard(recSword, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsFalse(CardListFilter.MatchesCard(recCommonEmpty, CardEditorTabKind.PlayerCard, enemyRefs, state));
            Assert.IsFalse(CardListFilter.MatchesCard(recCommonExplicit, CardEditorTabKind.PlayerCard, enemyRefs, state));

            // EnemyCard 탭에서는 플레이어 전용 필터(ShowTestOnly/WeaponClass/Rarity/CardType)가 무시됨
            state.WeaponClassFilter = WeaponClass.Sword;
            state.RarityFilter = CardRarity.Common;
            state.CardTypeFilter = "Attack";
            Assert.IsFalse(state.HasAnyFilter(includePlayerCardFilters: false));
            Assert.IsTrue(CardListFilter.MatchesCard(recEnemy, CardEditorTabKind.EnemyCard, enemyRefs, state));

            // EnemyCard 탭에서도 SearchQuery와 DirtyOnly는 적용됨
            state.SearchQuery = "고블린";
            Assert.IsTrue(state.HasAnyFilter(includePlayerCardFilters: false));
            Assert.IsTrue(CardListFilter.MatchesCard(recEnemy, CardEditorTabKind.EnemyCard, enemyRefs, state));
            state.DirtyOnly = true;
            Assert.IsFalse(CardListFilter.MatchesCard(recEnemy, CardEditorTabKind.EnemyCard, enemyRefs, state));
        }

        [Test]
        public void CardEditorPane_SectionOrder_AndEnemyTabHidesRarityAndWeaponClasses()
        {
            VisualTreeAsset paneUxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                "Assets/Editor/ModContentEditor/UI/Assets/CardEditorPane.uxml");
            Assert.IsNotNull(paneUxml, "CardEditorPane.uxml을 로드할 수 있어야 합니다.");

            VisualElement tree = paneUxml.CloneTree();
            VisualElement paneRoot = tree.Q("card-pane-root");
            Assert.IsNotNull(paneRoot);

            var expectedOrder = new[]
            {
                "card-header-section",
                "fold-basic",
                "fold-values-tags",
                "fold-targeting",
                "fold-aoe",
                "fold-special-upgrades",
                "fold-upgrade-preview",
                "fold-vfx"
            };
            CollectionAssert.AreEqual(expectedOrder, paneRoot.Children().Select(c => c.name).ToList());

            Assert.IsTrue(CardEditorPaneController.ShouldShowPlayerOnlyFields(CardEditorTabKind.PlayerCard));
            Assert.IsFalse(CardEditorPaneController.ShouldShowPlayerOnlyFields(CardEditorTabKind.EnemyCard));

            string root = CreateTempDir();
            var fs = new LocalModFileSystem();
            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(Path.Combine(root, "Core"), Path.Combine(root, "mods"), "Core");

            CardData enemyCard = CardTabClassifier.CreateNewEnemyCard("테스트공격");
            enemyCard.rarity = CardRarity.Rare;
            enemyCard.weaponClasses = new List<WeaponClass> { WeaponClass.Sword };
            var enemyRec = new ModRecord<CardData>(enemyCard.cardName, "Core", "", enemyCard, "", DateTime.UtcNow);

            var controller = new CardEditorPaneController(repo, null);

            // 플레이어 카드 탭 바인딩 시 표시
            controller.Bind(enemyRec, CardEditorTabKind.PlayerCard);
            Assert.AreEqual(DisplayStyle.Flex, controller.Root.Q("field-rarity").style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, controller.Root.Q("label-weapon-classes").style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, controller.Root.Q("field-weapon-classes").style.display.value);

            // 적 카드 탭 바인딩 시 숨김 + CardData 원본 값은 보존
            controller.Bind(enemyRec, CardEditorTabKind.EnemyCard);
            Assert.AreEqual(DisplayStyle.None, controller.Root.Q("field-rarity").style.display.value);
            Assert.AreEqual(DisplayStyle.None, controller.Root.Q("label-weapon-classes").style.display.value);
            Assert.AreEqual(DisplayStyle.None, controller.Root.Q("field-weapon-classes").style.display.value);
            Assert.AreEqual(CardRarity.Rare, enemyCard.rarity);
            CollectionAssert.AreEqual(new[] { WeaponClass.Sword }, enemyCard.weaponClasses);
        }

        [Test]
        public void ModContentEditorWindow_ContainsCompactFilterControlsInUxml()
        {
            VisualTreeAsset windowUxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                "Assets/Editor/ModContentEditor/UI/Assets/ModContentEditorWindow.uxml");
            Assert.IsNotNull(windowUxml, "ModContentEditorWindow.uxml을 로드할 수 있어야 합니다.");

            VisualElement root = windowUxml.CloneTree();
            Assert.IsNotNull(root.Q<TextField>("search-field"));
            Assert.IsNotNull(root.Q<Button>("btn-reset-filters"));
            Assert.IsNotNull(root.Q<Toggle>("toggle-show-testonly"));
            Assert.IsNotNull(root.Q<Toggle>("toggle-dirty-only"));
            Assert.IsNotNull(root.Q("player-card-filters"));
            Assert.IsNotNull(root.Q<DropdownField>("filter-weapon-class"));
            Assert.IsNotNull(root.Q<DropdownField>("filter-rarity"));
            Assert.IsNotNull(root.Q<DropdownField>("filter-card-type"));
            Assert.IsNotNull(root.Q<Button>("tab-dialogues"));
            Assert.IsNotNull(root.Q("dialogue-pane-host"));
        }

        // =====================================================================
        // 9. Dialogue YAML 라운드트립, ValidateDialogue, 워크스페이스, 자동 정렬 및 정적 Preview 테스트
        // =====================================================================
        [Test]
        public void CoreDialogues_RoundTrip_PreservesAllFieldsWithoutCoordinatesOrGetterId()
        {
            string dialoguesDir = Path.Combine(CoreModRoot, "YAML", "Dialogues");
            string[] files = Directory.GetFiles(dialoguesDir, "*.yaml", SearchOption.AllDirectories);
            Assert.Greater(files.Length, 0, "Core Dialogues YAML 파일이 존재해야 합니다.");

            var diffs = new List<string>();
            foreach (string file in files)
            {
                string raw = File.ReadAllText(file, Utf8NoBom);
                DialogueData original = _store.Deserialize<DialogueData>(raw);
                string serialized = _store.Serialize(original);

                Assert.IsFalse(Regex.IsMatch(serialized, @"(?m)^id\s*:"),
                    $"{Path.GetFileName(file)}: getter-only IIdentifiable.ID는 출력되면 안 됩니다.");
                Assert.IsFalse(Regex.IsMatch(serialized, @"(?m)^\s*(x|y|position)\s*:"),
                    $"{Path.GetFileName(file)}: 런타임 Dialogue YAML에 그래프 좌표가 기록되면 안 됩니다.");

                DialogueData roundTripped = _store.Deserialize<DialogueData>(serialized);
                CompareDialogues(Path.GetFileName(file), original, roundTripped, diffs);
            }

            Assert.IsEmpty(diffs, "Core Dialogues 라운드트립 불일치:\n" + string.Join("\n", diffs));
        }

        [Test]
        public void ValidateDialogue_ChecksErrorsWarnings_UsedExternalEntry_EndDialogue_BrokenRef_DupNode_AndMissingLua()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            string modsDir = Path.Combine(root, "mods");
            string userDir = Path.Combine(modsDir, "UserMod");

            var fs = new LocalModFileSystem();
            fs.EnsureDirectory(Path.Combine(coreDir, "Scripts", "Choices"));
            fs.WriteAllText(Path.Combine(coreDir, "Scripts", "Choices", "Forge_Upgrade.lua"), "function ExecuteChoice(dm) end");

            // 1. 정상 다이얼로그: USED 외부 진입 + 빈 choices 종료 노드 + "" 정식 종료 + Core Choice Lua 존재 -> 이슈 0건
            var validDialogue = new DialogueData
            {
                dialogueID = "Forge_Test_Dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = "고대의 대장간",
                        lines = new List<string> { "환영합니다." },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "강화", nextNodeID = "AFTER", luaScript = "Forge_Upgrade" },
                            new ChoiceData { description = "떠난다", nextNodeID = "", luaScript = "" }
                        }
                    },
                    new DialogueNode
                    {
                        nodeID = "AFTER",
                        speakerName = "고대의 대장간",
                        lines = new List<string> { "완료." },
                        choices = new List<ChoiceData>() // 선택지 0개 유효 종료 노드
                    },
                    new DialogueNode
                    {
                        nodeID = "USED",
                        speakerName = "고대의 대장간",
                        lines = new List<string> { "이미 사용됨." },
                        choices = new List<ChoiceData>()
                    }
                }
            };
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Dialogues", "Forge_Test_Dialogue.yaml"), validDialogue);

            // 2. 오류 & 경고 집약 다이얼로그 (유저 모드)
            var badDialogue = new DialogueData
            {
                dialogueID = "Bad_Event_Dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = "테스트 화자",
                        lines = new List<string>(), // Warning: NODE_LINES_EMPTY
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "끊어진 참조", nextNodeID = "NO_SUCH_NODE", luaScript = "" }, // Error: BROKEN_NEXT_NODE
                            new ChoiceData { description = "레거시 종료", nextNodeID = "END_DIALOGUE", luaScript = "Scripts/Choices/Forge_Upgrade.lua" }, // Warning: LEGACY_END_DIALOGUE + CHOICE_LUA_FORMAT
                            new ChoiceData { description = "없는 루아", nextNodeID = "", luaScript = "Missing_Choice_Script" } // Warning: CHOICE_LUA_MISSING
                        }
                    },
                    new DialogueNode
                    {
                        nodeID = "DUP_NODE",
                        speakerName = "화자",
                        lines = new List<string> { "고립1" },
                        choices = new List<ChoiceData>()
                    },
                    new DialogueNode
                    {
                        nodeID = "DUP_NODE", // Error: NODE_ID_DUPLICATE
                        speakerName = "화자",
                        lines = new List<string> { "중복" },
                        choices = new List<ChoiceData>()
                    },
                    new DialogueNode
                    {
                        nodeID = "", // Error: NODE_ID_EMPTY
                        speakerName = "화자",
                        lines = new List<string> { "빈 ID" },
                        choices = new List<ChoiceData>()
                    }
                }
            };
            _store.Save(fs, Path.Combine(userDir, "YAML", "Dialogues", "WrongFileName.yaml"), badDialogue); // Error: FILENAME_MISMATCH

            // 3. startNodeID 미존재 다이얼로그
            var missingStart = new DialogueData
            {
                dialogueID = "Missing_Start_Dialogue",
                startNodeID = "NON_EXISTENT",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode { nodeID = "A", speakerName = "화자", lines = new List<string> { "hi" }, choices = new List<ChoiceData>() }
                }
            };
            _store.Save(fs, Path.Combine(userDir, "YAML", "Dialogues", "Missing_Start_Dialogue.yaml"), missingStart);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreDir, modsDir, "UserMod");
            var validator = new ModContentValidator(repo);

            ModRecord<DialogueData> validRec = repo.GetAllDialogueRecordsInMod("Core").First(r => r.Id == "Forge_Test_Dialogue");
            List<ValidationIssue> validIssues = validator.ValidateDialogue(validRec);
            Assert.IsEmpty(validIssues, "정상 다이얼로그(USED/빈 choices/유효 Lua)는 경고/오류가 없어야 합니다: " + string.Join(", ", validIssues));

            ModRecord<DialogueData> badRec = repo.GetAllDialogueRecordsInMod("UserMod").First(r => r.Id == "Bad_Event_Dialogue");
            List<ValidationIssue> badIssues = validator.ValidateDialogue(badRec);

            Assert.IsTrue(badIssues.Any(i => i.Code == "FILENAME_MISMATCH" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(badIssues.Any(i => i.Code == "NODE_ID_EMPTY" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(badIssues.Any(i => i.Code == "NODE_ID_DUPLICATE" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(badIssues.Any(i => i.Code == "BROKEN_NEXT_NODE" && i.Severity == ValidationSeverity.Error));
            Assert.IsTrue(badIssues.Any(i => i.Code == "NODE_LINES_EMPTY" && i.Severity == ValidationSeverity.Warning));
            Assert.IsTrue(badIssues.Any(i => i.Code == "LEGACY_END_DIALOGUE" && i.Severity == ValidationSeverity.Warning));
            Assert.IsTrue(badIssues.Any(i => i.Code == "CHOICE_LUA_FORMAT" && i.Severity == ValidationSeverity.Warning));
            Assert.IsTrue(badIssues.Any(i => i.Code == "CHOICE_LUA_MISSING" && i.Severity == ValidationSeverity.Warning));
            Assert.IsTrue(badIssues.Any(i => i.Code == "ORPHAN_NODE" && i.Severity == ValidationSeverity.Warning));

            ModRecord<DialogueData> startRec = repo.GetAllDialogueRecordsInMod("UserMod").First(r => r.Id == "Missing_Start_Dialogue");
            List<ValidationIssue> startIssues = validator.ValidateDialogue(startRec);
            Assert.IsTrue(startIssues.Any(i => i.Code == "START_NODE_NOT_FOUND" && i.Severity == ValidationSeverity.Error));
        }

        [Test]
        public void DialogueWorkspace_CreateUserMod_Override_ChoiceLuaScaffold_AndSpeakerAutoComplete()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            string modsDir = Path.Combine(root, "mods");
            var fs = new LocalModFileSystem();

            DialogueData coreDlg = CardTabClassifier.CreateNewDialogue("Hideout_Guide_Test");
            coreDlg.nodes[0].speakerName = "인도자";
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Dialogues", "Hideout_Guide_Test.yaml"), coreDlg);

            NPCUnitData enemy = CardTabClassifier.CreateNewUnit("Goblin_Test");
            enemy.displayName = "고블린 척후병";
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Enemies", "Goblin_Test.yaml"), enemy);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreDir, modsDir, "Core");

            // CreateUserMod가 YAML/Dialogues 및 Scripts/Choices 폴더를 생성하는지 검증
            ModLayerInfo newMod = repo.CreateUserMod("StoryMod");
            Assert.IsNotNull(newMod);
            Assert.IsTrue(Directory.Exists(Path.Combine(newMod.RootPath, "YAML", "Dialogues")));
            Assert.IsTrue(Directory.Exists(Path.Combine(newMod.RootPath, "Scripts", "Choices")));

            // 하위 레이어 읽기 전용 + 오버라이드 생성 + 수정 저장 + 원복
            ModRecord<DialogueData> inherited = repo.GetDialoguesForActiveMod(includeInheritedLowerLayers: true)
                .First(r => r.Id == "Hideout_Guide_Test");
            Assert.IsTrue(inherited.IsReadOnlyFromLowerLayer);

            ModRecord<DialogueData> ovr = repo.CreateDialogueOverrideInActiveMod(inherited);
            Assert.IsFalse(ovr.IsReadOnlyFromLowerLayer);
            Assert.AreEqual(ModOverrideState.Override, ovr.OverrideMetadata.State);

            ovr.Data.nodes[0].lines[0] = "수정된 대사";
            ovr.RefreshDirtyState(_store);
            Assert.IsTrue(ovr.IsDirty);
            Assert.AreEqual(1, repo.SaveModifiedOnly());
            Assert.IsFalse(ovr.IsDirty);

            // 화자 자동완성 수집 (Dialogues + Enemies + 플레이어)
            List<string> speakers = repo.CollectKnownSpeakerNames();
            CollectionAssert.Contains(speakers, "플레이어");
            CollectionAssert.Contains(speakers, "인도자");
            CollectionAssert.Contains(speakers, "고블린 척후병");

            // Choice Lua 스캐폴드 템플릿 규격 확인
            string luaTemplate = ModLuaScaffoldTemplates.BuildChoiceLuaTemplate("Story_Reward");
            StringAssert.Contains("function CanSelect(dm)", luaTemplate);
            StringAssert.Contains("function ExecuteChoice(dm)", luaTemplate);
            StringAssert.Contains("function GetDescription(dm)", luaTemplate);
            StringAssert.DoesNotContain("CS.", luaTemplate);
            StringAssert.DoesNotContain("io.", luaTemplate);
            StringAssert.DoesNotContain("os.", luaTemplate);

            // 오버라이드 원복
            repo.RevertDialogueOverride(ovr);
            ModRecord<DialogueData> afterRevert = repo.GetDialoguesForActiveMod(includeInheritedLowerLayers: true)
                .First(r => r.Id == "Hideout_Guide_Test");
            Assert.AreEqual("Core", afterRevert.ModId);
            Assert.IsTrue(afterRevert.IsReadOnlyFromLowerLayer);
        }

        [Test]
        public void DialogueGraphLayoutCalculator_DefendsCycles_AndSeparatesUsedGroup()
        {
            var cyclic = new DialogueData
            {
                dialogueID = "Cyclic_Test",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        lines = new List<string> { "1" },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "다음", nextNodeID = "LOOP_A", luaScript = "" }
                        }
                    },
                    new DialogueNode
                    {
                        nodeID = "LOOP_A",
                        lines = new List<string> { "2" },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "처음으로", nextNodeID = "START", luaScript = "" },
                            new ChoiceData { description = "자기자신", nextNodeID = "LOOP_A", luaScript = "" }
                        }
                    },
                    new DialogueNode
                    {
                        nodeID = "USED",
                        lines = new List<string> { "외부 진입" },
                        choices = new List<ChoiceData>()
                    }
                }
            };

            Dictionary<string, Vector2> layout = DialogueGraphLayoutCalculator.ComputeLayout(cyclic);
            Assert.AreEqual(3, layout.Count);
            Assert.Less(layout["START"].x, layout["LOOP_A"].x, "좌→우 레이어 배치되어야 합니다.");
            Assert.Greater(layout["USED"].y, layout["START"].y, "외부 진입(USED) 그룹은 주 흐름 아래에 분리 배치되어야 합니다.");
        }

        [Test]
        public void DialoguePreviewSession_SupportsArbitraryEntry_LuaVirtualTransition_AndHistoryStepBack()
        {
            var dlg = new DialogueData
            {
                dialogueID = "Preview_Test",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = "플레이어",
                        lines = new List<string> { "첫 번째 줄", "두 번째 줄" },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "대장간 강화", nextNodeID = "DONE", luaScript = "Forge_Upgrade" }
                        }
                    },
                    new DialogueNode
                    {
                        nodeID = "DONE",
                        speakerName = "대장간",
                        lines = new List<string> { "강화 완료" },
                        choices = new List<ChoiceData>() // 0개 선택지 종료 노드
                    },
                    new DialogueNode
                    {
                        nodeID = "USED",
                        speakerName = "대장간",
                        lines = new List<string> { "이미 사용됨" },
                        choices = new List<ChoiceData>()
                    }
                }
            };

            var session = new DialoguePreviewSession();

            // 1. 임의 노드(USED)에서 시작
            session.Start(dlg, "USED");
            Assert.AreEqual("USED", session.CurrentNodeId);
            Assert.IsFalse(session.IsEnded);
            Assert.AreEqual("이미 사용됨", session.CurrentLineText);

            // 2. START에서 시작 -> 줄 넘기기 -> 선택지 모드 -> Lua 가상 전이
            session.Start(dlg, "START");
            Assert.AreEqual("START", session.CurrentNodeId);
            Assert.AreEqual(0, session.CurrentLineIndex);
            Assert.IsFalse(session.IsChoiceMode);
            Assert.IsFalse(session.CanStepBack);

            Assert.IsTrue(session.AdvanceLine());
            Assert.AreEqual(1, session.CurrentLineIndex);
            Assert.IsFalse(session.IsChoiceMode);

            Assert.IsTrue(session.AdvanceLine());
            Assert.IsTrue(session.IsChoiceMode);

            Assert.IsTrue(session.SelectChoice(0));
            Assert.AreEqual("DONE", session.CurrentNodeId);
            Assert.IsTrue(session.LastTransitionUsedLua);
            Assert.AreEqual("Forge_Upgrade", session.LastLuaScriptName);
            Assert.IsTrue(session.IsVisitedNode("START"));
            Assert.IsTrue(session.IsVisitedNode("DONE"));
            Assert.IsTrue(session.IsVisitedEdge("START", 0, "DONE"));

            // 3. 히스토리 스택 뒤로가기 (선택지 전이 롤백 포함)
            Assert.IsTrue(session.StepBack());
            Assert.AreEqual("START", session.CurrentNodeId);
            Assert.IsTrue(session.IsChoiceMode);
            Assert.IsFalse(session.LastTransitionUsedLua);
            Assert.IsFalse(session.IsVisitedNode("DONE"), "뒤로가기 시 지나온 노드 하이라이트도 롤백되어야 합니다.");
            Assert.IsFalse(session.IsVisitedEdge("START", 0, "DONE"));

            // 4. 다시 전이 후 선택지 0개 노드 종료 확인
            Assert.IsTrue(session.SelectChoice(0));
            Assert.IsTrue(session.AdvanceLine()); // DONE 선택지 모드 진입
            Assert.IsTrue(session.IsChoiceMode);
            Assert.IsTrue(session.SelectChoice(0)); // "대화를 끝마친다."
            Assert.IsTrue(session.IsEnded);
        }

        // =====================================================================
        // 8. 카드 아이콘 경로 매핑/복사/해제 & CardPreview 뷰모델/UI 테스트
        // =====================================================================
        [Test]
        public void CardIconPathHelper_ValidatesCardId_Extensions_AndBuildsCanonicalPath()
        {
            string modRoot = CreateTempDir();
            var fs = new LocalModFileSystem();

            Assert.IsTrue(CardIconPathHelper.IsValidCardIdForIcon("강타_테스트", out _));
            Assert.IsFalse(CardIconPathHelper.IsValidCardIdForIcon("", out _));
            Assert.IsFalse(CardIconPathHelper.IsValidCardIdForIcon("../escape", out _));
            Assert.IsFalse(CardIconPathHelper.IsValidCardIdForIcon("a/b", out _));
            Assert.IsFalse(CardIconPathHelper.IsValidCardIdForIcon("a..b", out _));

            Assert.IsTrue(CardIconPathHelper.IsSupportedImageExtension("icon.png"));
            Assert.IsTrue(CardIconPathHelper.IsSupportedImageExtension("icon.JPG"));
            Assert.IsTrue(CardIconPathHelper.IsSupportedImageExtension("icon.jpeg"));
            Assert.IsFalse(CardIconPathHelper.IsSupportedImageExtension("icon.gif"));
            Assert.IsFalse(CardIconPathHelper.IsSupportedImageExtension("icon.txt"));
            Assert.IsTrue(CardIconPathHelper.IsPngExtension("a.PNG"));
            Assert.IsFalse(CardIconPathHelper.IsPngExtension("a.jpg"));

            Assert.AreEqual("Icons/Cards/강타.png", CardIconPathHelper.BuildRelativeCardIconPath("강타"));
            Assert.IsTrue(CardIconPathHelper.TryBuildTargetCardIconPath(modRoot, "강타", out string targetPath, out string pathErr), pathErr);
            Assert.AreEqual(
                Path.GetFullPath(Path.Combine(modRoot, "Icons", "Cards", "강타.png")),
                targetPath);

            // 원본 검증: 미존재/미지원 거부
            Assert.IsFalse(CardIconPathHelper.ValidateSourceImagePath(fs, Path.Combine(modRoot, "missing.png"), out _));
            string badExt = Path.Combine(modRoot, "note.txt");
            File.WriteAllText(badExt, "hello", Utf8NoBom);
            Assert.IsFalse(CardIconPathHelper.ValidateSourceImagePath(fs, badExt, out _));
        }

        [Test]
        public void CardIconAssetService_ImportsPng_ConvertsJpg_OverwritesWithCacheInvalidation_AndRemovesOnlyActiveMod()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            string userModDir = Path.Combine(root, "mods", "MyMod");
            string externalDir = Path.Combine(root, "External");
            Directory.CreateDirectory(externalDir);

            var fs = new LocalModFileSystem();
            using var loader = new EditorIconPreviewLoader();

            // 1. Core 기본 아이콘과 외부 PNG/JPG 샘플 생성
            byte[] redPng = CreateSolidColorPngBytes(4, 4, Color.red);
            byte[] bluePng = CreateSolidColorPngBytes(8, 8, Color.blue);
            byte[] greenJpg = CreateSolidColorJpgBytes(6, 6, Color.green);

            string coreIconPath = Path.Combine(coreDir, "Icons", "Cards", "Slash.png");
            fs.WriteAllBytes(coreIconPath, redPng);

            string extPng1 = Path.Combine(externalDir, "ext1.png");
            string extPng2 = Path.Combine(externalDir, "ext2.png");
            string extJpg = Path.Combine(externalDir, "ext3.jpg");
            File.WriteAllBytes(extPng1, redPng);
            File.WriteAllBytes(extPng2, bluePng);
            File.WriteAllBytes(extJpg, greenJpg);

            // 2. 유저 모드에 PNG 복사 저장
            Assert.IsTrue(CardIconAssetService.ImportCardIcon(fs, userModDir, "Slash", extPng1, loader, out string savedPath, out string err), err);
            Assert.AreEqual(Path.GetFullPath(Path.Combine(userModDir, "Icons", "Cards", "Slash.png")), savedPath);
            Assert.IsTrue(File.Exists(savedPath));
            Texture2D tex1 = loader.LoadTexture(savedPath);
            Assert.IsNotNull(tex1);
            Assert.AreEqual(4, tex1.width);

            // 3. 동일 경로 덮어쓰기(교체) 시 캐시 무효화로 즉시 새 텍스처(8x8) 반영
            Assert.IsTrue(CardIconAssetService.ImportCardIcon(fs, userModDir, "Slash", extPng2, loader, out string overwrittenPath, out err), err);
            Assert.AreEqual(savedPath, overwrittenPath);
            Texture2D tex2 = loader.LoadTexture(overwrittenPath);
            Assert.IsNotNull(tex2);
            Assert.AreEqual(8, tex2.width);

            // 4. JPG 입력 시 PNG로 변환 저장되어 확장자 규약 준수
            Assert.IsTrue(CardIconAssetService.ImportCardIcon(fs, userModDir, "JpgCard", extJpg, loader, out string jpgSavedPath, out err), err);
            Assert.AreEqual(".png", Path.GetExtension(jpgSavedPath));
            byte[] convertedBytes = File.ReadAllBytes(jpgSavedPath);
            Assert.AreEqual(0x89, convertedBytes[0]);
            Assert.AreEqual((byte)'P', convertedBytes[1]);
            Texture2D texJpg = loader.LoadTexture(jpgSavedPath);
            Assert.IsNotNull(texJpg);
            Assert.AreEqual(6, texJpg.width);

            // 5. 해제 시 활성 모드(MyMod) 아이콘만 삭제되고 Core 아이콘은 보존됨
            Assert.IsTrue(CardIconAssetService.RemoveCardIcon(fs, userModDir, "Slash", loader, out string removedPath, out err), err);
            Assert.AreEqual(savedPath, removedPath);
            Assert.IsFalse(File.Exists(savedPath));
            Assert.IsTrue(File.Exists(coreIconPath), "하위 레이어(Core)의 아이콘은 삭제되면 안 됩니다.");
            Assert.IsNull(loader.LoadTexture(savedPath));
            Assert.IsFalse(CardIconAssetService.RemoveCardIcon(fs, userModDir, "Slash", loader, out _, out err), "이미 없는 아이콘 해제는 false 반환");
            Assert.IsNull(err);
        }

        [Test]
        public void CardPreviewBuilder_FormatsTokens_WeaponClasses_Tags_AndHidesPlayerMetaForEnemyTab()
        {
            CardData card = CardTabClassifier.CreateNewPlayerCard("가시 폭발");
            card.displayName = "만개 가시 폭발";
            card.cardType = "Attack";
            card.rarity = CardRarity.Rare;
            card.stamina = 70;
            card.weaponClasses = new List<WeaponClass> { WeaponClass.Sword, WeaponClass.Spear };
            card.targetType = "SingleEnemy";
            card.targetMinDistance = 1;
            card.targetMaxDistance = 2;
            card.description = "피해 {damage}. 배율 {mult}. 미정 {unknown}. [effect.Thorns] 부여. [cardtag.Exhaust].";
            card.baseValues = new Dictionary<string, float>
            {
                { "damage", 12f },
                { "mult", 1.5f }
            };
            card.defaultTags = new List<string> { "Exhaust", "Preserve" };

            // 플레이어 카드 탭 뷰모델
            CardPreviewViewModel playerVm = CardPreviewBuilder.Build(card, isPlayerCardTab: true, iconPath: "C:/dummy/Slash.png", isFallbackIcon: false);
            Assert.AreEqual("만개 가시 폭발", playerVm.Title);
            Assert.AreEqual("70", playerVm.CostText);
            Assert.AreEqual("공격", playerVm.CardTypeLabel);
            Assert.IsTrue(playerVm.ShowPlayerOnlyMetadata);
            Assert.AreEqual("희귀", playerVm.RarityLabel);
            Assert.IsTrue(playerVm.WeaponClassSummary.Contains(WeaponClassUtility.GetDisplayName(WeaponClass.Sword)));
            Assert.IsTrue(playerVm.WeaponClassSummary.Contains(WeaponClassUtility.GetDisplayName(WeaponClass.Spear)));
            Assert.AreEqual("피해 12. 배율 1.5. 미정 {unknown}. Thorns 부여. 소멸.", playerVm.DescriptionPreview);
            Assert.IsTrue(playerVm.HasCustomIcon);
            CollectionAssert.AreEqual(new[] { "Exhaust", "Preserve" }, playerVm.Tags);
            Assert.IsNotEmpty(playerVm.RangeSummary);

            // displayName이 비어 있으면 cardName으로 폴백
            card.displayName = null;
            CardPreviewViewModel fallbackNameVm = CardPreviewBuilder.Build(card, isPlayerCardTab: true, iconPath: string.Empty, isFallbackIcon: true);
            Assert.AreEqual("가시 폭발", fallbackNameVm.Title);
            Assert.IsFalse(fallbackNameVm.HasCustomIcon);

            // 적 카드 탭에서는 weaponClass / rarity 숨김
            CardPreviewViewModel enemyVm = CardPreviewBuilder.Build(card, isPlayerCardTab: false, iconPath: string.Empty, isFallbackIcon: true);
            Assert.IsFalse(enemyVm.ShowPlayerOnlyMetadata);
            Assert.IsEmpty(enemyVm.RarityLabel);
            Assert.IsEmpty(enemyVm.WeaponClassSummary);
        }

        [Test]
        public void CardEditorPane_HostsCardPreviewInFoldBasicRightColumn_AndUpdatesLiveAndRespectsEnemyTab()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            var fs = new LocalModFileSystem();
            var repo = new ModWorkspaceRepository(fs, _store);

            CardData card = CardTabClassifier.CreateNewPlayerCard("LivePreviewCard");
            card.displayName = "초기 이름";
            card.cardType = "Attack";
            card.rarity = CardRarity.Rare;
            card.stamina = 45;
            card.weaponClasses = new List<WeaponClass> { WeaponClass.Bow };
            card.description = "피해 {damage}";
            card.baseValues["damage"] = 9f;
            card.defaultTags = new List<string> { "Exhaust" };
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "LivePreviewCard.yaml"), card);

            repo.LoadAll(coreDir, Path.Combine(root, "mods"), "Core");
            ModRecord<CardData> rec = repo.GetAllCardRecordsInMod("Core").First();

            using var loader = new EditorIconPreviewLoader();
            var controller = new CardEditorPaneController(repo, loader);
            controller.Bind(rec, CardEditorTabKind.PlayerCard);

            // fold-basic 내부 우측 2컬럼에 CardPreviewElement 배치 확인
            Foldout foldBasic = controller.Root.Q<Foldout>("fold-basic");
            VisualElement rightCol = foldBasic.Q("basic-right-column");
            Assert.IsNotNull(rightCol, "fold-basic 내부에 basic-right-column이 있어야 합니다.");
            CardPreviewElement previewEl = rightCol.Q<CardPreviewElement>("card-preview-element");
            Assert.IsNotNull(previewEl, "우측 2컬럼에 CardPreviewElement가 배치되어야 합니다.");

            // 초기 프리뷰 값 검증
            Assert.AreEqual("초기 이름", previewEl.Q<Label>("preview-title-label").text);
            Assert.AreEqual("45", previewEl.Q<Label>("preview-cost-text").text);
            Assert.AreEqual("피해 9", previewEl.Q<Label>("preview-description-label").text);
            Assert.AreEqual(DisplayStyle.Flex, previewEl.Q("preview-meta-row").style.display.value);

            // 편집 값 변경 후 RefreshDerivedPreviews 호출 -> 즉시 반영
            rec.Data.displayName = "변경된 이름";
            rec.Data.stamina = 60;
            rec.Data.baseValues["damage"] = 18f;
            controller.RefreshDerivedPreviews();
            Assert.AreEqual("변경된 이름", previewEl.Q<Label>("preview-title-label").text);
            Assert.AreEqual("60", previewEl.Q<Label>("preview-cost-text").text);
            Assert.AreEqual("피해 18", previewEl.Q<Label>("preview-description-label").text);

            // 아이콘 컨트롤 존재 확인 (미지정 상태 -> 해제 버튼 비활성화)
            Assert.IsNotNull(controller.Root.Q("icon-dropzone"));
            Assert.IsNotNull(controller.Root.Q<Button>("btn-pick-icon"));
            Assert.IsFalse(controller.Root.Q<Button>("btn-clear-icon").enabledSelf);

            // 적 카드 탭 바인딩 시 CardPreview 내부 rarity/weaponClass 메타 행도 숨김
            controller.Bind(rec, CardEditorTabKind.EnemyCard);
            CardPreviewElement enemyPreviewEl = controller.Root.Q<CardPreviewElement>("card-preview-element");
            Assert.AreEqual(DisplayStyle.None, enemyPreviewEl.Q("preview-meta-row").style.display.value);
        }

        // =====================================================================
        // [180] 정적 Lua 린터 & 인라인 Lua 빠른 편집·저장 단위 테스트
        // =====================================================================

        [Test]
        public void LuaStaticLinter_SandboxAndRefReturn_ReportsErrorsAndIgnoresCommentsAndStrings()
        {
            var fs = new LocalModFileSystem();
            var repo = new ModWorkspaceRepository(fs, _store);
            var linter = new ModLuaStaticLinter(repo);

            string lua = string.Join("\n", new[]
            {
                "local card = {}",
                "-- CS.System.IO.File.ReadAllText('ignored')",
                "--[[ io.open('block_comment_ignored') ]]",
                "local msg = \"os.execute('string_ignored') Vector3(0,0,0)\"",
                "function card:Execute(info)",
                "    local x = CS.UnityEngine.Time.time",
                "    local f = io.open('bad')",
                "    local v = Vector3(1, 2, 3)",
                "end",
                "function card:OnBeforeDealDamage(info)",
                "    if info.damage <= 0 then return end",
                "    info.damage = info.damage + 2",
                "end",
                "return card"
            });

            List<ValidationIssue> issues = linter.Lint(lua, new LuaLintContext
            {
                Kind = ModLuaScriptKind.Card,
                FieldKeyPrefix = "luaScript"
            });

            Assert.IsTrue(issues.Any(i => i.Severity == ValidationSeverity.Error && i.Code == "LUA_SANDBOX_FORBIDDEN" && i.LineNumber == 6),
                "6행 CS.* 금지 전역이 Error로 검출되어야 합니다.");
            Assert.IsTrue(issues.Any(i => i.Severity == ValidationSeverity.Error && i.Code == "LUA_SANDBOX_FORBIDDEN" && i.LineNumber == 7),
                "7행 io.* 금지 전역이 Error로 검출되어야 합니다.");
            Assert.IsTrue(issues.Any(i => i.Severity == ValidationSeverity.Error && i.Code == "LUA_UNITY_PREFIX_MISSING" && i.LineNumber == 8),
                "8행 UnityEngine. 접두사 누락이 Error로 검출되어야 합니다.");
            Assert.IsTrue(issues.Any(i => i.Severity == ValidationSeverity.Error && i.Code == "LUA_REF_EVENT_BARE_RETURN" && i.LineNumber == 11),
                "11행 ref 이벤트 bare return이 Error로 검출되어야 합니다.");
            Assert.IsTrue(issues.Any(i => i.Severity == ValidationSeverity.Error && i.Code == "LUA_REF_EVENT_RETURN_MISSING" && i.LineNumber == 10),
                "10행 ref 이벤트 최상위 return info 누락이 Error로 검출되어야 합니다.");
            Assert.IsFalse(issues.Any(i => i.LineNumber == 2 || i.LineNumber == 3 || i.LineNumber == 4),
                "주석과 문자열 리터럴 내부의 키워드는 오탐하지 않아야 합니다.");
        }

        [Test]
        public void LuaStaticLinter_CallbackContractTypos_ReportsWarningsAcrossAllFourKinds()
        {
            var fs = new LocalModFileSystem();
            var repo = new ModWorkspaceRepository(fs, _store);
            var linter = new ModLuaStaticLinter(repo);

            // 1. Choice: Execute / GetDesc 오타 + 유효 콜백 0개
            string badChoice = "function Execute(dm)\nend\nfunction GetDesc(dm)\n    return ''\nend\n";
            List<ValidationIssue> choiceIssues = linter.Lint(badChoice, new LuaLintContext { Kind = ModLuaScriptKind.Choice });
            Assert.IsTrue(choiceIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_TYPO" && i.Message.Contains("ExecuteChoice")));
            Assert.IsTrue(choiceIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_TYPO" && i.Message.Contains("GetDescription")));
            Assert.IsTrue(choiceIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_MISSING_CONTRACT"));
            Assert.IsFalse(ModContentValidator.HasErrors(choiceIssues), "콜백 오타는 Warning이어야 하며 Error로 저장을 차단하지 않아야 합니다.");

            // 2. Predicate: Eval 오타
            string badPred = "function Eval(ctx)\n    return true\nend\n";
            List<ValidationIssue> predIssues = linter.Lint(badPred, new LuaLintContext { Kind = ModLuaScriptKind.Predicate });
            Assert.IsTrue(predIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_TYPO" && i.Message.Contains("Evaluate")));
            Assert.IsTrue(predIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_MISSING_CONTRACT"));

            // 3. Card: Excute 오타 (헬퍼 함수 ApplyBonus는 오탐 없음)
            string badCard = "local card = {}\nfunction card:ApplyBonus()\nend\nfunction card:Excute(info)\nend\nreturn card\n";
            List<ValidationIssue> cardIssues = linter.Lint(badCard, new LuaLintContext { Kind = ModLuaScriptKind.Card });
            Assert.IsTrue(cardIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_TYPO" && i.Message.Contains("Execute")));
            Assert.IsFalse(cardIssues.Any(i => i.Message.Contains("ApplyBonus")), "일반 헬퍼 메서드는 오타로 오탐하지 않아야 합니다.");

            // 4. Unit: ChooseCards + OnPhaseChanged 오타
            string badUnit = "local enemy = {}\nfunction enemy:ChooseCards(c)\n    return nil\nend\nfunction enemy:OnPhaseChanged(c)\nend\nreturn enemy\n";
            List<ValidationIssue> unitIssues = linter.Lint(badUnit, new LuaLintContext { Kind = ModLuaScriptKind.Unit });
            Assert.IsTrue(unitIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_TYPO" && i.Message.Contains("ChooseCard")));
            Assert.IsTrue(unitIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_TYPO" && i.Message.Contains("OnPhaseChange")));
            Assert.IsTrue(unitIssues.Any(i => i.Severity == ValidationSeverity.Warning && i.Code == "LUA_CALLBACK_MISSING_CONTRACT"));
        }

        [Test]
        public void LuaStaticLinter_IdLiteralReferencesAndCaseMismatch_ValidatesAgainstMergedDb()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            var fs = new LocalModFileSystem();

            // 샘플 DB 구축 (Card / Relic / Battle / Effect / NarrativeFlag / Dialogue)
            CardData validCard = CardTabClassifier.CreateNewPlayerCard("ValidStrike");
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "ValidStrike.yaml"), validCard);
            fs.WriteAllText(Path.Combine(coreDir, "YAML", "Relics", "ValidRelic.yaml"), "relicName: ValidRelic\n");
            fs.WriteAllText(Path.Combine(coreDir, "YAML", "Battles", "ValidBattle.yaml"), "battleName: ValidBattle\n");
            fs.WriteAllText(Path.Combine(coreDir, "YAML", "Effects", "Bleeding.yaml"), "effectName: Bleeding\n");
            _store.Save(fs, Path.Combine(coreDir, "YAML", "NarrativeFlags", "story_met_npc.yaml"), new NarrativeFlagData { flagId = "story_met_npc" });

            var dlg = new DialogueData
            {
                dialogueID = "Test_Npc_Dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = "NPC",
                        lines = new List<string> { "안녕" },
                        choices = new List<ChoiceData>
                        {
                            // 디스크 파일명은 Forge_Upgrade.lua 이지만 YAML은 대소문자 다르게 forge_upgrade 참조
                            new ChoiceData { description = "진행", nextNodeID = "NEXT", luaScript = "forge_upgrade" }
                        }
                    },
                    new DialogueNode
                    {
                        nodeID = "NEXT",
                        speakerName = "NPC",
                        lines = new List<string> { "끝" },
                        choices = new List<ChoiceData>()
                    }
                }
            };
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Dialogues", "Test_Npc_Dialogue.yaml"), dlg);

            // 대소문자가 다른 실제 디스크 파일 생성 + 내부 ID 참조 혼합(유효 + 무효)
            string choiceLua = string.Join("\n", new[]
            {
                "function CanSelect(dm)",
                "    return dm:HasRelic(\"ValidRelic\") and dm:HasRelic(\"MissingRelic\")",
                "end",
                "function ExecuteChoice(dm)",
                "    dm:AddCard(\"ValidStrike\")",
                "    dm:AddCard(\"MissingCard\")",
                "    dm:StartBattle(\"ValidBattle\")",
                "    dm:StartBattle(\"MissingBattle\")",
                "    dm:OverrideNextNode(\"NEXT\")",
                "    dm:OverrideNextNode(\"MISSING_NODE\")",
                "    dm:SetFlag(\"story_met_npc\", true)",
                "    dm:SetFlag(\"missing_flag\", true)",
                "    dm:MarkDialogueSeen(\"Test_Npc_Dialogue\")",
                "    dm:MarkDialogueSeen(\"Missing_Dialogue\")",
                "    dm:QueryCondition(\"unknown_query\")",
                "end"
            });
            fs.WriteAllText(Path.Combine(coreDir, "Scripts", "Choices", "Forge_Upgrade.lua"), choiceLua);

            // 카드 Lua: 유효/무효 이펙트 참조
            string cardLua = "local card = {}\nfunction card:Execute(info)\n    info.caster:TakeEffect(info.caster, \"Bleeding\", 1, 0)\n    info.caster:TakeEffect(info.caster, \"MissingEffect\", 1, 0)\nend\nreturn card\n";
            fs.WriteAllText(Path.Combine(coreDir, "Scripts", "Cards", "ValidStrike.lua"), cardLua);

            // 유닛 YAML + AI Lua: 유효/무효 카드 반환
            NPCUnitData unit = CardTabClassifier.CreateNewUnit("TestEnemy");
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Enemies", "TestEnemy.yaml"), unit);
            string unitLua = "local enemy = {}\nfunction enemy:ChooseCard(c)\n    if true then return \"ValidStrike\" end\n    return \"GhostEnemyCard\"\nend\nreturn enemy\n";
            fs.WriteAllText(Path.Combine(coreDir, "Scripts", "Enemies", "TestEnemy.lua"), unitLua);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreDir, Path.Combine(root, "mods"), "Core");
            var validator = new ModContentValidator(repo);

            // Dialogue 검증: 대소문자 불일치 + Choice 내부 누락 ID 7종 검출 (유효 ID는 무경고)
            ModRecord<DialogueData> dlgRec = repo.GetAllDialogueRecordsInMod("Core").First();
            List<ValidationIssue> dlgIssues = validator.ValidateDialogue(dlgRec);

            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_FILENAME_CASE_MISMATCH" && i.Severity == ValidationSeverity.Warning),
                "YAML luaScript와 실제 디스크 파일명 대소문자 불일치가 검출되어야 합니다.");
            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_REF_RELIC_MISSING" && i.Message.Contains("MissingRelic")));
            Assert.IsFalse(dlgIssues.Any(i => i.Code == "LUA_REF_RELIC_MISSING" && i.Message.Contains("ValidRelic")));
            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_REF_CARD_MISSING" && i.Message.Contains("MissingCard")));
            Assert.IsFalse(dlgIssues.Any(i => i.Code == "LUA_REF_CARD_MISSING" && i.Message.Contains("ValidStrike")));
            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_REF_BATTLE_MISSING" && i.Message.Contains("MissingBattle")));
            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_REF_NODE_MISSING" && i.Message.Contains("MISSING_NODE")));
            Assert.IsFalse(dlgIssues.Any(i => i.Code == "LUA_REF_NODE_MISSING" && i.Message.Contains("\"NEXT\"")));
            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_REF_FLAG_MISSING" && i.Message.Contains("missing_flag")));
            Assert.IsFalse(dlgIssues.Any(i => i.Code == "LUA_REF_FLAG_MISSING" && i.Message.Contains("story_met_npc")));
            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_REF_DIALOGUE_MISSING" && i.Message.Contains("Missing_Dialogue")));
            Assert.IsTrue(dlgIssues.Any(i => i.Code == "LUA_REF_QUERY_UNKNOWN" && i.Message.Contains("unknown_query")));

            // Card 검증: 누락 이펙트 검출
            ModRecord<CardData> cardRec = repo.GetAllCardRecordsInMod("Core").First();
            List<ValidationIssue> cardIssues = validator.ValidateCard(cardRec);
            Assert.IsTrue(cardIssues.Any(i => i.Code == "LUA_REF_EFFECT_MISSING" && i.Message.Contains("MissingEffect")));
            Assert.IsFalse(cardIssues.Any(i => i.Code == "LUA_REF_EFFECT_MISSING" && i.Message.Contains("Bleeding")));

            // Unit 검증: ChooseCard 누락 카드 ID 검출
            ModRecord<NPCUnitData> unitRec = repo.GetAllUnitRecordsInMod("Core").First();
            List<ValidationIssue> unitIssues = validator.ValidateUnit(unitRec);
            Assert.IsTrue(unitIssues.Any(i => i.Code == "LUA_REF_CARD_MISSING" && i.Message.Contains("GhostEnemyCard")));
            Assert.IsFalse(unitIssues.Any(i => i.Code == "LUA_REF_CARD_MISSING" && i.Message.Contains("ValidStrike")));
        }

        [Test]
        public void InlineLuaEditor_LiveValidationBlocksErrorAllowsWarningAndDetectsExternalModification()
        {
            string root = CreateTempDir();
            string coreDir = Path.Combine(root, "Core");
            var fs = new LocalModFileSystem();

            CardData card = CardTabClassifier.CreateNewPlayerCard("InlineTestCard");
            _store.Save(fs, Path.Combine(coreDir, "YAML", "Cards", "InlineTestCard.yaml"), card);
            string luaPath = Path.Combine(coreDir, "Scripts", "Cards", "InlineTestCard.lua");
            string initialLua = "local card = {}\nfunction card:Execute(info)\nend\nreturn card\n";
            fs.WriteAllText(luaPath, initialLua);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreDir, Path.Combine(root, "mods"), "Core");
            var validator = new ModContentValidator(repo);

            var editor = new InlineLuaEditorElement(repo, validator.LuaLinter);
            editor.Bind(
                luaPath,
                fileExists: true,
                isReadOnly: false,
                new LuaLintContext { Kind = ModLuaScriptKind.Card, ModId = "Core", FieldKeyPrefix = "luaScript" },
                () => ModLuaScaffoldTemplates.BuildCardLuaTemplate(card));

            Assert.IsFalse(editor.HasUnsavedChanges);
            Assert.IsFalse(editor.HasLintErrors);

            // 1. 샌드박스 위반 입력 -> 저장 전 실시간 ValidationBar(override provider) 및 TrySave 차단 확인
            TextField codeField = editor.Q<TextField>("lua-inline-code-field");
            Assert.IsNotNull(codeField);
            editor.SetBufferText("local card = {}\nfunction card:Execute(info)\n    local t = CS.UnityEngine.Time.time\nend\nreturn card\n");

            Assert.IsTrue(editor.HasUnsavedChanges);
            Assert.IsTrue(editor.HasLintErrors);

            ModRecord<CardData> rec = repo.GetAllCardRecordsInMod("Core").First();
            List<ValidationIssue> liveIssues = validator.ValidateCard(rec, path => editor.TryGetUnsavedBuffer(path, out string buf) ? buf : null);
            Assert.IsTrue(liveIssues.Any(i => i.Severity == ValidationSeverity.Error && i.Code == "LUA_SANDBOX_FORBIDDEN" && i.LineNumber == 3),
                "미저장 인라인 버퍼의 샌드박스 오류가 저장 전 ValidationBar에 실시간 노출되어야 합니다.");

            bool savedWithError = editor.TrySave(out string saveErr, skipExternalConfirm: true);
            Assert.IsFalse(savedWithError, "Error 심각도 린트 이슈가 있으면 Lua 저장이 차단되어야 합니다.");
            Assert.IsNotEmpty(saveErr);
            Assert.AreEqual(initialLua, fs.ReadAllText(luaPath), "저장 차단 시 디스크 파일이 변경되지 않아야 합니다.");

            // 2. Warning만 존재하는 코드(콜백 오타) -> 저장 허용 확인
            string warnLua = "local card = {}\nfunction card:Excute(info)\nend\nreturn card\n";
            editor.SetBufferText(warnLua);
            Assert.IsFalse(editor.HasLintErrors);
            Assert.IsTrue(editor.TrySave(out string warnErr, skipExternalConfirm: true), "Warning만 있는 경우 저장이 허용되어야 합니다.");
            Assert.IsNull(warnErr);
            Assert.IsFalse(editor.HasUnsavedChanges);
            Assert.AreEqual(warnLua, fs.ReadAllText(luaPath));

            // 3. 외부 파일 수정 감지: 미수정 상태에서는 자동 리로드, 편집 중 상태에서는 충돌 true 반환
            string externalLua = "local card = {}\nfunction card:Execute(info)\n    -- external\nend\nreturn card\n";
            fs.WriteAllText(luaPath, externalLua);
            File.SetLastWriteTimeUtc(luaPath, DateTime.UtcNow.AddSeconds(5));

            Assert.IsFalse(editor.CheckExternalModification(), "미수정 버퍼는 외부 변경 시 충돌 없이 자동 리로드되어야 합니다.");
            Assert.AreEqual(externalLua, editor.CurrentText);

            editor.SetBufferText("local card = {}\nfunction card:Execute(info)\n    -- local dirty\nend\nreturn card\n");
            fs.WriteAllText(luaPath, "local card = {}\nfunction card:Execute(info)\n    -- external2\nend\nreturn card\n");
            File.SetLastWriteTimeUtc(luaPath, DateTime.UtcNow.AddSeconds(10));

            Assert.IsTrue(editor.CheckExternalModification(), "미저장 편집 중 외부 변경이 감지되면 충돌 true를 반환해야 합니다.");
        }

        [Test]
        public void CoreMod_AllCardUnitChoiceLua_PassStaticLinterWithZeroErrors()
        {
            var fs = new LocalModFileSystem();
            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(CoreModRoot, null, "Core");
            var linter = new ModLuaStaticLinter(repo);

            var errors = new List<string>();

            foreach (ModRecord<CardData> card in repo.GetAllCardRecordsInMod("Core"))
            {
                string luaPath = repo.ResolveCardLuaPath("Core", card.Id, out bool exists, out bool caseMismatch, out string actualBase);
                if (!exists) continue;
                var issues = linter.Lint(fs.ReadAllText(luaPath), new LuaLintContext
                {
                    Kind = ModLuaScriptKind.Card,
                    ModId = "Core",
                    ExpectedBaseName = card.Id,
                    ActualDiskBaseName = actualBase,
                    IsCaseMismatch = caseMismatch
                });
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    errors.Add($"[Card:{card.Id}] {issue}");
                }
            }

            foreach (ModRecord<NPCUnitData> unit in repo.GetAllUnitRecordsInMod("Core"))
            {
                string luaPath = repo.ResolveUnitLuaPath("Core", unit.Id, out bool exists, out bool caseMismatch, out string actualBase);
                if (!exists) continue;
                var issues = linter.Lint(fs.ReadAllText(luaPath), new LuaLintContext
                {
                    Kind = ModLuaScriptKind.Unit,
                    ModId = "Core",
                    ExpectedBaseName = unit.Id,
                    ActualDiskBaseName = actualBase,
                    IsCaseMismatch = caseMismatch
                });
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    errors.Add($"[Unit:{unit.Id}] {issue}");
                }
            }

            foreach (ModRecord<DialogueData> dlg in repo.GetAllDialogueRecordsInMod("Core"))
            {
                if (dlg.Data?.nodes == null) continue;
                foreach (DialogueNode node in dlg.Data.nodes)
                {
                    if (node?.choices == null) continue;
                    foreach (ChoiceData ch in node.choices)
                    {
                        string norm = ModContentValidator.NormalizeChoiceLuaScriptName(ch?.luaScript);
                        if (string.IsNullOrEmpty(norm)) continue;
                        string luaPath = repo.ResolveChoiceLuaPath("Core", norm, out bool exists, out bool caseMismatch, out string actualBase);
                        if (!exists) continue;
                        var issues = linter.Lint(fs.ReadAllText(luaPath), new LuaLintContext
                        {
                            Kind = ModLuaScriptKind.Choice,
                            ModId = "Core",
                            ExpectedBaseName = norm,
                            ActualDiskBaseName = actualBase,
                            IsCaseMismatch = caseMismatch,
                            OwnerDialogue = dlg.Data
                        });
                        foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                        {
                            errors.Add($"[Choice:{dlg.Id}/{norm}] {issue}");
                        }
                    }
                }
            }

            foreach (ModRecord<DialogueRouteData> route in repo.GetAllDialogueRouteRecordsInMod("Core"))
            {
                string norm = ModContentValidator.NormalizeChoiceLuaScriptName(route.Data?.luaPredicate);
                if (string.IsNullOrEmpty(norm)) continue;
                string luaPath = repo.ResolvePredicateLuaPath("Core", norm, out bool exists, out bool caseMismatch, out string actualBase);
                if (!exists) continue;
                var issues = linter.Lint(fs.ReadAllText(luaPath), new LuaLintContext
                {
                    Kind = ModLuaScriptKind.Predicate,
                    ModId = "Core",
                    ExpectedBaseName = norm,
                    ActualDiskBaseName = actualBase,
                    IsCaseMismatch = caseMismatch
                });
                foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
                {
                    errors.Add($"[Predicate:{route.Id}/{norm}] {issue}");
                }
            }

            Assert.IsEmpty(errors, "Core 모드 Lua 스크립트에서 정적 린트 Error가 발생했습니다:\n" + string.Join("\n", errors));
        }

        [Test]
        public void DialoguePreviewPlayer_AdvanceButtonClick_AdvancesSingleLine_AndBrokenStartClearsStaleText()
        {
            var fs = new LocalModFileSystem();
            string tempRoot = CreateTempDir();
            string coreRoot = Path.Combine(tempRoot, "Core");
            Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "Dialogues"));

            var dlg1 = new DialogueData
            {
                dialogueID = "Preview_MultiLine",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = "고행자",
                        lines = new List<string> { "첫 번째 줄", "두 번째 줄", "세 번째 줄" },
                        choices = new List<ChoiceData>()
                    }
                }
            };
            var dlgBroken = new DialogueData
            {
                dialogueID = "Preview_Broken",
                startNodeID = "MISSING_NODE",
                nodes = new List<DialogueNode>()
            };

            _store.Save(fs, Path.Combine(coreRoot, "YAML", "Dialogues", "Preview_MultiLine.yaml"), dlg1);
            _store.Save(fs, Path.Combine(coreRoot, "YAML", "Dialogues", "Preview_Broken.yaml"), dlgBroken);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreRoot, null);
            List<ModRecord<DialogueData>> records = repo.GetDialoguesForActiveMod(true);
            ModRecord<DialogueData> rec1 = records.Find(r => r.Id == "Preview_MultiLine");
            ModRecord<DialogueData> recBroken = records.Find(r => r.Id == "Preview_Broken");

            var controller = new DialoguePreviewPlayerController(repo);
            try
            {
                // 타이핑 OFF 상태에서 버튼 클릭 시 대사가 1줄만 진행되는지 검증
                controller.SetTypingAnimationEnabled(false);

                controller.Bind(rec1, "START", autoStart: true);
                Button advanceBtn = controller.Root.Q<Button>(className: "mce-dg-preview-advance-btn");
                Label bodyLabel = controller.Root.Q<Label>(className: "mce-dg-preview-body");
                Assert.IsNotNull(advanceBtn);
                Assert.IsNotNull(bodyLabel);
                Assert.AreEqual("첫 번째 줄", bodyLabel.text);

                // _advanceBtn 클릭 시 Button.clicked(HandleAdvanceClicked)와 버블링 ClickEvent(HandleDialogueBoxClicked)가 동시에 발생해도 1회만 진행되어야 함
                MethodInfo boxClick = typeof(DialoguePreviewPlayerController).GetMethod("HandleDialogueBoxClicked", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo advClick = typeof(DialoguePreviewPlayerController).GetMethod("HandleAdvanceClicked", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(boxClick);
                Assert.IsNotNull(advClick);

                using (ClickEvent evt = ClickEvent.GetPooled())
                {
                    PropertyInfo targetProp = typeof(EventBase).GetProperty("target", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    targetProp?.SetValue(evt, advanceBtn);
                    advClick.Invoke(controller, null);
                    boxClick.Invoke(controller, new object[] { evt });
                }

                Assert.AreEqual("두 번째 줄", bodyLabel.text, "다음 버튼 클릭 시 대사가 2줄 건너뛰지 않고 1줄만 진행되어야 합니다.");

                // startNodeID가 깨진 대화로 전환 시 이전 대화 본문이 잔존하지 않아야 함
                controller.Bind(recBroken, "MISSING_NODE", autoStart: true);
                Assert.AreNotEqual("두 번째 줄", bodyLabel.text, "깨진 시작 노드 대화 전환 시 이전 대화 텍스트가 잔존하지 않아야 합니다.");
            }
            finally
            {
                controller.Dispose();
            }
        }

        [Test]
        public void DialogueNodeInspector_SetStartAndRenameNodeId_SynchronizesInspectorUI()
        {
            var fs = new LocalModFileSystem();
            string tempRoot = CreateTempDir();
            string coreRoot = Path.Combine(tempRoot, "Core");
            Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "Dialogues"));

            var dlg = new DialogueData
            {
                dialogueID = "Inspector_Sync_Dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode { nodeID = "START", speakerName = "화자", lines = new List<string> { "시작" }, choices = new List<ChoiceData>() },
                    new DialogueNode
                    {
                        nodeID = "SECOND",
                        speakerName = "화자",
                        lines = new List<string> { "둘째" },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "자기 루프", nextNodeID = "SECOND", luaScript = "" }
                        }
                    }
                }
            };
            _store.Save(fs, Path.Combine(coreRoot, "YAML", "Dialogues", "Inspector_Sync_Dialogue.yaml"), dlg);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreRoot, null);
            ModRecord<DialogueData> rec = repo.GetDialoguesForActiveMod(true)[0];

            var inspector = new DialogueNodeInspectorController(repo);
            inspector.Bind(rec, 1);

            // 1) "START 노드로 지정" 실행 후 즉시 인스펙터 UI가 "★ 현재 START 노드" 비활성 상태로 동기화되어야 함
            Button setStartBtn = inspector.Root.Query<Button>().ToList().Find(b => b.text == "START 노드로 지정");
            Assert.IsNotNull(setStartBtn);
            inspector.SetSelectedNodeAsStart();

            Assert.AreEqual("SECOND", rec.Data.startNodeID);
            Button updatedStartBtn = inspector.Root.Query<Button>().ToList().Find(b => b.text == "★ 현재 START 노드");
            Assert.IsNotNull(updatedStartBtn, "START 지정 직후 인스펙터 버튼 라벨이 갱신되어야 합니다.");
            Assert.IsFalse(updatedStartBtn.enabledSelf, "이미 START인 노드는 START 지정 버튼이 비활성화되어야 합니다.");

            // 2) nodeID 변경 후 자기참조 선택지 nextNodeID 필드 및 드롭다운이 즉시 새 ID를 반영해야 함
            inspector.RenameSelectedNodeId("SECOND_RENAMED");

            Assert.AreEqual("SECOND_RENAMED", rec.Data.startNodeID);
            TextField nextField = inspector.Root.Query<TextField>().ToList().Find(f => f.label == "nextNodeID");
            Assert.IsNotNull(nextField);
            Assert.AreEqual("SECOND_RENAMED", nextField.value, "nodeID 변경 직후 인스펙터 내 자기참조 nextNodeID UI가 즉시 갱신되어야 합니다.");
            DropdownField nextDrop = inspector.Root.Query<DropdownField>().ToList().Find(d => d.label == "대상 노드");
            Assert.IsNotNull(nextDrop);
            CollectionAssert.Contains(nextDrop.choices, "SECOND_RENAMED", "nodeID 변경 직후 인스펙터 드롭다운 후보 목록이 갱신되어야 합니다.");
        }

        [Test]
        public void ValidateDialogue_DetectsDuplicateAndInvalidDialogueId()
        {
            var fs = new LocalModFileSystem();
            string tempRoot = CreateTempDir();
            string coreRoot = Path.Combine(tempRoot, "Core");
            Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "Dialogues"));

            var dlg1 = new DialogueData
            {
                dialogueID = "Town_Guide_Dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode> { new DialogueNode { nodeID = "START", lines = new List<string> { "hi" } } }
            };
            _store.Save(fs, Path.Combine(coreRoot, "YAML", "Dialogues", "Town_Guide_Dialogue.yaml"), dlg1);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreRoot, null);
            var validator = new ModContentValidator(repo);

            ModRecord<DialogueData> dupRec = repo.AddNewDialogue(new DialogueData
            {
                dialogueID = "town_guide_dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode> { new DialogueNode { nodeID = "START", lines = new List<string> { "dup" } } }
            });
            Assert.IsTrue(validator.ValidateDialogue(dupRec).Exists(i => i.Code == "ID_DUPLICATE"));

            ModRecord<DialogueData> badRec = repo.AddNewDialogue(new DialogueData
            {
                dialogueID = "Invalid/Name!",
                startNodeID = "START",
                nodes = new List<DialogueNode> { new DialogueNode { nodeID = "START", lines = new List<string> { "bad" } } }
            });
            Assert.IsTrue(validator.ValidateDialogue(badRec).Exists(i => i.Code == "ID_INVALID"));
        }

        [Test]
        public void InlineLuaDraftStore_PreservesBufferAcrossRebuildsAndDetectsCrossTabErrors()
        {
            var fs = new LocalModFileSystem();
            string tempRoot = CreateTempDir();
            string coreRoot = Path.Combine(tempRoot, "Core");
            Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "Dialogues"));
            Directory.CreateDirectory(Path.Combine(coreRoot, "Scripts", "Choices"));
            Directory.CreateDirectory(Path.Combine(coreRoot, "Scripts", "Cards"));

            string choicePath = Path.Combine(coreRoot, "Scripts", "Choices", "Draft_Choice.lua");
            fs.WriteAllText(choicePath, "function ExecuteChoice(dm)\nend\n");
            string cardPath = Path.Combine(coreRoot, "Scripts", "Cards", "Draft_Card.lua");
            fs.WriteAllText(cardPath, "local card = {}\nfunction card:Execute(info)\nend\nreturn card\n");

            var dlg = new DialogueData
            {
                dialogueID = "Draft_Dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = "화자",
                        lines = new List<string> { "테스트" },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "선택", nextNodeID = "", luaScript = "Draft_Choice" }
                        }
                    }
                }
            };
            _store.Save(fs, Path.Combine(coreRoot, "YAML", "Dialogues", "Draft_Dialogue.yaml"), dlg);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreRoot, null);
            var linter = new ModLuaStaticLinter(repo);

            ModRecord<DialogueData> dlgRec = repo.GetDialoguesForActiveMod(true)[0];
            var inspector = new DialogueNodeInspectorController(repo, linter);
            inspector.Bind(dlgRec, 0);

            InlineLuaEditorElement choiceEditor = inspector.Root.Q<InlineLuaEditorElement>();
            Assert.IsNotNull(choiceEditor);
            string editedLua = "function ExecuteChoice(dm)\n    local x = CS.System.IO\nend\n";
            choiceEditor.SetBufferText(editedLua);
            Assert.IsTrue(repo.LuaDrafts.HasAnyDrafts);

            // 인스펙터 강제 재바인딩(RebuildUI) 및 FocusChoiceLua 호출 후에도 미저장 버퍼와 토글 텍스트가 보존되어야 함
            inspector.Bind(dlgRec, 0);
            inspector.FocusChoiceLua(0, 2);

            InlineLuaEditorElement reboundEditor = inspector.Root.Q<InlineLuaEditorElement>();
            Assert.IsNotNull(reboundEditor);
            Assert.IsTrue(reboundEditor.HasUnsavedChanges, "리빌드 후에도 미저장 Lua 버퍼 상태가 유지되어야 합니다.");
            Assert.AreEqual(editedLua, reboundEditor.CurrentText, "리빌드/라인 점프 시 편집 중이던 Lua 코드가 유실되지 않아야 합니다.");

            Button toggleBtn = inspector.Root.Query<Button>().ToList().Find(b => b.text == "인라인 ▲");
            Assert.IsNotNull(toggleBtn, "FocusChoiceLua로 펼칠 때 토글 버튼 텍스트가 '인라인 ▲'로 동기화되어야 합니다.");

            // 교차 탭 Lua 드래프트 일괄 검증 확인 (카드 Lua 오류 등록 후 모든 드래프트 린트 시 검출)
            var cardEditor = new InlineLuaEditorElement(repo, linter);
            cardEditor.Bind(cardPath, true, false, new LuaLintContext { Kind = ModLuaScriptKind.Card, ModId = "Core" }, null);
            cardEditor.SetBufferText("local card = {}\nfunction card:Execute(info)\n    local v = Vector3(1,2,3)\nend\nreturn card\n");

            Assert.AreEqual(2, repo.LuaDrafts.Count);
            int errorDraftCount = 0;
            foreach (ModLuaDraftEntry draft in repo.LuaDrafts.GetAllDrafts())
            {
                var issues = linter.Lint(draft.Text, draft.LintContext as LuaLintContext);
                if (ModContentValidator.HasErrors(issues)) errorDraftCount++;
            }
            Assert.AreEqual(2, errorDraftCount, "모든 탭의 미저장 Lua 드래프트 오류가 파일 쓰기 전 일괄 검출되어야 합니다.");
        }

        [Test]
        public void UserMod_ReferencingCoreChoiceOrPredicateLua_LocksInlineEditorReadOnly()
        {
            var fs = new LocalModFileSystem();
            string tempRoot = CreateTempDir();
            string coreRoot = Path.Combine(tempRoot, "Core");
            string userModsRoot = Path.Combine(tempRoot, "UserMods");
            string modARoot = Path.Combine(userModsRoot, "ModA");

            Directory.CreateDirectory(Path.Combine(coreRoot, "Scripts", "Choices"));
            Directory.CreateDirectory(Path.Combine(coreRoot, "Scripts", "Predicates"));
            Directory.CreateDirectory(Path.Combine(modARoot, "YAML", "Dialogues"));
            Directory.CreateDirectory(Path.Combine(modARoot, "YAML", "DialogueRoutes"));

            string coreChoicePath = Path.Combine(coreRoot, "Scripts", "Choices", "Core_SharedChoice.lua");
            string corePredPath = Path.Combine(coreRoot, "Scripts", "Predicates", "Core_SharedPred.lua");
            const string originalChoice = "function ExecuteChoice(dm)\nend\n";
            const string originalPred = "function Evaluate(ctx)\n    return true\nend\n";
            fs.WriteAllText(coreChoicePath, originalChoice);
            fs.WriteAllText(corePredPath, originalPred);

            var modDlg = new DialogueData
            {
                dialogueID = "ModA_Dialogue",
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = "화자",
                        lines = new List<string> { "유저 모드 대사" },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData { description = "코어 선택지 참조", nextNodeID = "", luaScript = "Core_SharedChoice" }
                        }
                    }
                }
            };
            _store.Save(fs, Path.Combine(modARoot, "YAML", "Dialogues", "ModA_Dialogue.yaml"), modDlg);

            var modRoute = new DialogueRouteData
            {
                routeId = "ModA_Route",
                targetKey = "Hideout_Guide",
                dialogueID = "ModA_Dialogue",
                luaPredicate = "Core_SharedPred"
            };
            _store.Save(fs, Path.Combine(modARoot, "YAML", "DialogueRoutes", "ModA_Route.yaml"), modRoute);

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreRoot, userModsRoot, "ModA");
            var linter = new ModLuaStaticLinter(repo);

            // 1) ResolveChoiceLuaPath / ResolvePredicateLuaPath가 실제 소유 모드("Core")를 반환해야 함
            repo.ResolveChoiceLuaPath("ModA", "Core_SharedChoice", out bool cExists, out _, out _, out string cOwner);
            Assert.IsTrue(cExists);
            Assert.AreEqual("Core", cOwner);

            repo.ResolvePredicateLuaPath("ModA", "Core_SharedPred", out bool pExists, out _, out _, out string pOwner);
            Assert.IsTrue(pExists);
            Assert.AreEqual("Core", pOwner);

            // 2) 유저 모드 Dialogue/Route의 인라인 편집기가 Core Lua를 읽기 전용으로 잠그고 덮어쓰기를 차단해야 함
            ModRecord<DialogueData> dlgRec = repo.GetAllDialogueRecordsInMod("ModA").First();
            Assert.IsFalse(dlgRec.IsReadOnlyFromLowerLayer);
            var inspector = new DialogueNodeInspectorController(repo, linter);
            inspector.Bind(dlgRec, 0);
            InlineLuaEditorElement choiceEditor = inspector.Root.Q<InlineLuaEditorElement>();
            Assert.IsNotNull(choiceEditor);
            Assert.IsFalse(choiceEditor.TrySave(out _), "유저 모드에서 하위(Core) Choice Lua 덮어쓰기는 차단되어야 합니다.");
            Assert.AreEqual(originalChoice, fs.ReadAllText(coreChoicePath));

            ModRecord<DialogueRouteData> routeRec = repo.GetAllDialogueRouteRecordsInMod("ModA").First();
            Assert.IsFalse(routeRec.IsReadOnlyFromLowerLayer);
            var routePane = new DialogueRouteEditorPaneController(repo, linter);
            routePane.Bind(routeRec);
            InlineLuaEditorElement predEditor = routePane.Root.Q<InlineLuaEditorElement>();
            Assert.IsNotNull(predEditor);
            Assert.IsFalse(predEditor.TrySave(out _), "유저 모드에서 하위(Core) Predicate Lua 덮어쓰기는 차단되어야 합니다.");
            Assert.AreEqual(originalPred, fs.ReadAllText(corePredPath));
        }

        [Test]
        public void LuaStaticLinter_LongBracketStrings_AndExternalCreateDeleteDetection()
        {
            var fs = new LocalModFileSystem();
            string tempRoot = CreateTempDir();
            string coreRoot = Path.Combine(tempRoot, "Core");
            Directory.CreateDirectory(Path.Combine(coreRoot, "Scripts", "Cards"));

            var repo = new ModWorkspaceRepository(fs, _store);
            repo.LoadAll(coreRoot, null);
            var linter = new ModLuaStaticLinter(repo);

            // 1) 긴 대괄호 문자열([[...]], [=[...]=]) 내부의 CS./Vector3(는 오탐 Error가 나지 않아야 함
            string longStrLua = "local card = {}\nlocal doc = [[\n  CS.System.IO.File.ReadAllText('x')\n  Vector3(1, 2, 3)\n]]\nfunction card:Execute(info)\nend\nreturn card\n";
            List<ValidationIssue> issues = linter.Lint(longStrLua, new LuaLintContext { Kind = ModLuaScriptKind.Card, ModId = "Core" });
            Assert.IsFalse(ModContentValidator.HasErrors(issues), "긴 대괄호 문자열 내부 텍스트는 샌드박스 오류로 오탐되지 않아야 합니다.");

            // 2) 외부 파일 신규 생성 및 삭제 감지 확인
            string luaPath = Path.Combine(coreRoot, "Scripts", "Cards", "ExtWatch.lua");
            var editor = new InlineLuaEditorElement(repo, linter);
            editor.Bind(luaPath, fileExists: false, isReadOnly: false, new LuaLintContext { Kind = ModLuaScriptKind.Card, ModId = "Core" }, null);
            Assert.IsFalse(editor.FileExists);

            string createdLua = "local card = {}\nfunction card:Execute(info)\nend\nreturn card\n";
            fs.WriteAllText(luaPath, createdLua);
            Assert.IsFalse(editor.CheckExternalModification(), "미수정 상태에서 외부 신규 생성 시 자동 리로드되어야 합니다.");
            Assert.IsTrue(editor.FileExists);
            Assert.AreEqual(createdLua, editor.CurrentText);

            editor.SetBufferText("local card = {}\nfunction card:Execute(info)\n    -- dirty\nend\nreturn card\n");
            fs.DeleteFile(luaPath);
            Assert.IsTrue(editor.CheckExternalModification(), "편집 중 외부에서 파일이 삭제되면 충돌 true를 반환해야 합니다.");
        }

        private static byte[] CreateSolidColorPngBytes(int width, int height, Color color)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color[width * height];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
                tex.SetPixels(pixels);
                tex.Apply();
                return tex.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static byte[] CreateSolidColorJpgBytes(int width, int height, Color color)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color[width * height];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
                tex.SetPixels(pixels);
                tex.Apply();
                return tex.EncodeToJPG(90);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private string CreateTempDir()
        {
            string path = Path.Combine(Path.GetTempPath(), "P109ModEditorTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            _tempDirs.Add(path);
            return path;
        }

        private static void CompareCards(string label, CardData a, CardData b, List<string> diffs)
        {
            if (a.cardName != b.cardName) diffs.Add($"{label}: cardName '{a.cardName}' != '{b.cardName}'");
            if ((a.displayName ?? "") != (b.displayName ?? "")) diffs.Add($"{label}: displayName");
            if (a.cardType != b.cardType) diffs.Add($"{label}: cardType");
            if (a.targetType != b.targetType) diffs.Add($"{label}: targetType");
            if (a.parsedTargetType != b.parsedTargetType) diffs.Add($"{label}: parsedTargetType");
            if (a.targetMinDistance != b.targetMinDistance) diffs.Add($"{label}: targetMinDistance");
            if (a.targetMaxDistance != b.targetMaxDistance) diffs.Add($"{label}: targetMaxDistance");
            if (a.targetCount != b.targetCount) diffs.Add($"{label}: targetCount");
            if (a.minTargetCount != b.minTargetCount) diffs.Add($"{label}: minTargetCount");
            if (a.allowDuplicateTarget != b.allowDuplicateTarget) diffs.Add($"{label}: allowDuplicateTarget");
            if (a.isPiercing != b.isPiercing) diffs.Add($"{label}: isPiercing");
            if (a.ignoreObstacles != b.ignoreObstacles) diffs.Add($"{label}: ignoreObstacles");
            if (a.rarity != b.rarity) diffs.Add($"{label}: rarity");
            if (a.obtainSource != b.obtainSource) diffs.Add($"{label}: obtainSource");
            if (a.stamina != b.stamina) diffs.Add($"{label}: stamina");
            if (a.consumesFrenzy != b.consumesFrenzy) diffs.Add($"{label}: consumesFrenzy");
            if ((a.vfxPreset ?? "") != (b.vfxPreset ?? "")) diffs.Add($"{label}: vfxPreset");
            if ((a.vfxColor ?? "") != (b.vfxColor ?? "")) diffs.Add($"{label}: vfxColor");
            if ((a.description ?? "") != (b.description ?? "")) diffs.Add($"{label}: description");

            if (!a.weaponClasses.SequenceEqual(b.weaponClasses)) diffs.Add($"{label}: weaponClasses");
            if (!a.defaultTags.SequenceEqual(b.defaultTags)) diffs.Add($"{label}: defaultTags");

            CompareDict(label + ".baseValues", a.baseValues, b.baseValues, diffs);
            CompareAreas(label + ".additionalEffectAreaList", a.additionalEffectAreaList, b.additionalEffectAreaList, diffs);

            if (a.specialUpgrades.Count != b.specialUpgrades.Count)
            {
                diffs.Add($"{label}: specialUpgrades.Count {a.specialUpgrades.Count} != {b.specialUpgrades.Count}");
            }
            else
            {
                for (int i = 0; i < a.specialUpgrades.Count; i++)
                {
                    CardUpgradeOptionData ua = a.specialUpgrades[i];
                    CardUpgradeOptionData ub = b.specialUpgrades[i];
                    string p = $"{label}.specialUpgrades[{i}]";
                    if (ua.upgradeId != ub.upgradeId) diffs.Add($"{p}.upgradeId");
                    if (ua.tier != ub.tier) diffs.Add($"{p}.tier");
                    if (ua.maxBaseMaxDistance != ub.maxBaseMaxDistance) diffs.Add($"{p}.maxBaseMaxDistance");
                    if (ua.costDelta != ub.costDelta) diffs.Add($"{p}.costDelta");
                    if (ua.areaDistanceDelta != ub.areaDistanceDelta) diffs.Add($"{p}.areaDistanceDelta");
                    CompareDict(p + ".valueDeltas", ua.valueDeltas, ub.valueDeltas, diffs);
                    CompareDict(p + ".valueOverrides", ua.valueOverrides, ub.valueOverrides, diffs);
                    CompareAreas(p + ".overrideEffectAreaList", ua.overrideEffectAreaList, ub.overrideEffectAreaList, diffs);
                }
            }
        }

        private static void CompareUnits(string label, NPCUnitData a, NPCUnitData b, List<string> diffs)
        {
            if (a.unitId != b.unitId) diffs.Add($"{label}: unitId");
            if ((a.prefabAddress ?? "") != (b.prefabAddress ?? "")) diffs.Add($"{label}: prefabAddress");
            if ((a.className ?? "") != (b.className ?? "")) diffs.Add($"{label}: className");
            if (a.monsterType != b.monsterType) diffs.Add($"{label}: monsterType");
            if (a.appearLevel != b.appearLevel) diffs.Add($"{label}: appearLevel");
            if (a.threatCost != b.threatCost) diffs.Add($"{label}: threatCost");
            if ((a.displayName ?? "") != (b.displayName ?? "")) diffs.Add($"{label}: displayName");
            if (a.isBoss != b.isBoss) diffs.Add($"{label}: isBoss");
            if (Mathf.Abs(a.phase2HealthRatioThreshold - b.phase2HealthRatioThreshold) > 0.0001f) diffs.Add($"{label}: phase2HealthRatioThreshold");
            if (a.hasATBTurn != b.hasATBTurn) diffs.Add($"{label}: hasATBTurn");
            if (a.isTaunt != b.isTaunt) diffs.Add($"{label}: isTaunt");
            if (a.minDropGoldAmount != b.minDropGoldAmount) diffs.Add($"{label}: minDropGoldAmount");
            if (a.maxDropGoldAmount != b.maxDropGoldAmount) diffs.Add($"{label}: maxDropGoldAmount");
            if (!a.unitTags.SequenceEqual(b.unitTags)) diffs.Add($"{label}: unitTags");

            if ((a.characterStat == null) != (b.characterStat == null))
            {
                diffs.Add($"{label}: characterStat null mismatch");
            }
            else if (a.characterStat != null)
            {
                if (Mathf.Abs(a.characterStat.maxHealth - b.characterStat.maxHealth) > 0.0001f) diffs.Add($"{label}: stat.maxHealth");
                if (Mathf.Abs(a.characterStat.maxStamina - b.characterStat.maxStamina) > 0.0001f) diffs.Add($"{label}: stat.maxStamina");
                if (Mathf.Abs(a.characterStat.staminaRegenPerSecond - b.characterStat.staminaRegenPerSecond) > 0.0001f) diffs.Add($"{label}: stat.staminaRegenPerSecond");
                if (a.characterStat.moveRange != b.characterStat.moveRange) diffs.Add($"{label}: stat.moveRange");
            }
        }

        private static void CompareDict(string label, Dictionary<string, float> a, Dictionary<string, float> b, List<string> diffs)
        {
            int ca = a != null ? a.Count : 0;
            int cb = b != null ? b.Count : 0;
            if (ca != cb)
            {
                diffs.Add($"{label}: count {ca} != {cb}");
                return;
            }
            if (a == null) return;
            foreach (var kvp in a)
            {
                if (!b.TryGetValue(kvp.Key, out float bv) || Mathf.Abs(kvp.Value - bv) > 0.0001f)
                {
                    diffs.Add($"{label}[{kvp.Key}]: {kvp.Value} != {bv}");
                }
            }
        }

        private static void CompareAreas(string label, List<EffectArea> a, List<EffectArea> b, List<string> diffs)
        {
            int ca = a != null ? a.Count : 0;
            int cb = b != null ? b.Count : 0;
            if (ca != cb)
            {
                diffs.Add($"{label}: count {ca} != {cb}");
                return;
            }
            if (a == null) return;
            for (int i = 0; i < ca; i++)
            {
                EffectArea ea = a[i];
                EffectArea eb = b[i];
                if (ea.areaType != eb.areaType) diffs.Add($"{label}[{i}].areaType");
                if (ea.distance != eb.distance) diffs.Add($"{label}[{i}].distance");
                if (ea.width != eb.width) diffs.Add($"{label}[{i}].width");
                if (ea.isPiercing != eb.isPiercing) diffs.Add($"{label}[{i}].isPiercing");
                if (ea.ignoreObstacles != eb.ignoreObstacles) diffs.Add($"{label}[{i}].ignoreObstacles");
                var pa = ea.pattern ?? new List<string>();
                var pb = eb.pattern ?? new List<string>();
                if (!pa.SequenceEqual(pb)) diffs.Add($"{label}[{i}].pattern");
            }
        }

        private static void CompareDialogues(string label, DialogueData a, DialogueData b, List<string> diffs)
        {
            if ((a.dialogueID ?? "") != (b.dialogueID ?? "")) diffs.Add($"{label}: dialogueID '{a.dialogueID}' != '{b.dialogueID}'");
            if ((a.startNodeID ?? "") != (b.startNodeID ?? "")) diffs.Add($"{label}: startNodeID '{a.startNodeID}' != '{b.startNodeID}'");

            var na = a.nodes ?? new List<DialogueNode>();
            var nb = b.nodes ?? new List<DialogueNode>();
            if (na.Count != nb.Count)
            {
                diffs.Add($"{label}: nodes.Count {na.Count} != {nb.Count}");
                return;
            }

            for (int i = 0; i < na.Count; i++)
            {
                DialogueNode nodeA = na[i];
                DialogueNode nodeB = nb[i];
                string np = $"{label}.nodes[{i}]";
                if ((nodeA.nodeID ?? "") != (nodeB.nodeID ?? "")) diffs.Add($"{np}.nodeID");
                if ((nodeA.speakerName ?? "") != (nodeB.speakerName ?? "")) diffs.Add($"{np}.speakerName");

                var la = nodeA.lines ?? new List<string>();
                var lb = nodeB.lines ?? new List<string>();
                if (!la.SequenceEqual(lb)) diffs.Add($"{np}.lines");

                var ca = nodeA.choices ?? new List<ChoiceData>();
                var cb = nodeB.choices ?? new List<ChoiceData>();
                if (ca.Count != cb.Count)
                {
                    diffs.Add($"{np}.choices.Count {ca.Count} != {cb.Count}");
                    continue;
                }

                for (int c = 0; c < ca.Count; c++)
                {
                    string cp = $"{np}.choices[{c}]";
                    if ((ca[c].description ?? "") != (cb[c].description ?? "")) diffs.Add($"{cp}.description");
                    if ((ca[c].nextNodeID ?? "") != (cb[c].nextNodeID ?? "")) diffs.Add($"{cp}.nextNodeID");
                    if ((ca[c].luaScript ?? "") != (cb[c].luaScript ?? "")) diffs.Add($"{cp}.luaScript");
                }
            }
        }
    }
}
