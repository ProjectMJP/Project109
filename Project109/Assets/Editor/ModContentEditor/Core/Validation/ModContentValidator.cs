using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using GameItem.Types;
using Project109.ModContentEditor.Core.Workspace;

namespace Project109.ModContentEditor.Core.Validation
{
    /// <summary>
    /// 저장 전 카드(CardData) 및 유닛(NPCUnitData)의 무결성을 검증합니다.
    /// Core 모드와 유저 모드의 카드 태그 심각도 분기(Error vs Warning) 및
    /// audit-project.ps1 / ModIntegrityEditTests 호환 규칙을 포함합니다.
    /// </summary>
    public sealed class ModContentValidator
    {
        public static readonly HashSet<string> ValidCardTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Attack", "Skill", "Power", "Curse", "Status"
        };

        public static readonly HashSet<string> ValidAreaTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "Single", "HexFill", "HexRing", "HexCone", "DirectionalLine", "HexCross", "HexTri", "Pattern", "WholeMap"
        };

        /// <summary>
        /// 런타임 외부 진입점(예: InteractableObject/RestoreBonfire의 USED 노드)으로 허용되는 기본 노드 ID 목록입니다.
        /// [179]에서는 해당 dialogueID를 가리키는 DialogueRoutes의 overrideStartNodeID도 동적으로 합산됩니다.
        /// </summary>
        public static readonly HashSet<string> ExternalEntryNodeIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "USED"
        };

        /// <summary>
        /// 지정 대화에 대해 기본 ExternalEntryNodeIds("USED")와 DialogueRoutes의 overrideStartNodeID를 합산 반환합니다.
        /// </summary>
        public HashSet<string> GetEffectiveExternalEntryNodeIds(string modId, string dialogueId)
        {
            var result = new HashSet<string>(ExternalEntryNodeIds, StringComparer.Ordinal);
            if (_repo == null || string.IsNullOrWhiteSpace(dialogueId))
            {
                return result;
            }

            Dictionary<string, DialogueRouteData> routes = _repo.GetMergedDialogueRoutesUpToMod(modId);
            foreach (DialogueRouteData route in routes.Values)
            {
                if (route == null || string.IsNullOrWhiteSpace(route.overrideStartNodeID)) continue;
                if (string.Equals(route.dialogueID, dialogueId, StringComparison.Ordinal))
                {
                    result.Add(route.overrideStartNodeID.Trim());
                }
            }

            return result;
        }

        public const string LegacyEndDialogueToken = "END_DIALOGUE";

        private static readonly char[] ForbiddenIdChars = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

        private static readonly Regex ValueTokenRegex = new Regex(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);
        private static readonly Regex RichTokenRegex = new Regex(@"\[(effect|keyword|cardtag)\.([^\]]+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly ModWorkspaceRepository _repo;
        private readonly IPrefabAddressValidator _prefabValidator;
        private readonly ModLuaStaticLinter _luaLinter;

        public ModLuaStaticLinter LuaLinter => _luaLinter;

        public ModContentValidator(ModWorkspaceRepository repo, IPrefabAddressValidator prefabValidator = null)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _prefabValidator = prefabValidator;
            _luaLinter = new ModLuaStaticLinter(_repo);
        }

        public static bool IsValidIdSyntax(string id, out string reason)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                reason = "ID는 비어 있을 수 없습니다.";
                return false;
            }

            if (id.IndexOfAny(ForbiddenIdChars) >= 0)
            {
                reason = "ID에 파일명 금지 문자(\\/:*?\"<>|)가 포함되어 있습니다.";
                return false;
            }

            if (!string.Equals(id, id.Trim(), StringComparison.Ordinal))
            {
                reason = "ID 앞뒤에 공백을 둘 수 없습니다.";
                return false;
            }

            reason = null;
            return true;
        }

        public static bool TryParseAxialPatternOffset(string entry, out int dq, out int dr)
        {
            dq = 0;
            dr = 0;
            if (string.IsNullOrWhiteSpace(entry)) return false;

            string[] parts = entry.Split(',');
            return parts.Length == 2 &&
                   int.TryParse(parts[0].Trim(), out dq) &&
                   int.TryParse(parts[1].Trim(), out dr);
        }

        public List<ValidationIssue> ValidateCard(ModRecord<CardData> record, Func<string, string> luaContentOverrideProvider = null)
        {
            var issues = new List<ValidationIssue>();
            if (record == null || record.Data == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "cardName", "CARD_NULL", "카드 데이터가 null입니다."));
                return issues;
            }

            CardData card = record.Data;
            bool isCore = string.Equals(record.ModId, ModWorkspaceRepository.CoreModId, StringComparison.Ordinal);

            // 1. 필수 ID / 중복 / 파일명 일치
            if (!IsValidIdSyntax(card.cardName, out string idReason))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "cardName", "ID_INVALID", idReason));
            }
            else
            {
                if (_repo.HasDuplicateIdInMod(record.ModId, isCard: true, card.cardName, excludeId: record.Id))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "cardName", "ID_DUPLICATE",
                        $"동일 모드({record.ModId}) 내에 대소문자 구분 없이 중복되는 카드 ID가 존재합니다: '{card.cardName}'"));
                }

                if (!record.IsNewUnsaved && !string.IsNullOrEmpty(record.FilePath))
                {
                    string baseName = Path.GetFileNameWithoutExtension(record.FilePath);
                    if (!string.Equals(baseName, card.cardName, StringComparison.Ordinal))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, "cardName", "FILENAME_MISMATCH",
                            $"디스크 파일명('{baseName}')과 내부 cardName('{card.cardName}')이 일치하지 않습니다."));
                    }
                }
            }

            // 2. 열거형 · 수치 · 범위 논리 오류
            if (string.IsNullOrWhiteSpace(card.cardType) || !ValidCardTypes.Contains(card.cardType.Trim()))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "cardType", "CARD_TYPE_INVALID",
                    $"유효하지 않은 cardType입니다: '{card.cardType}' (허용: Attack, Skill, Power, Curse, Status)"));
            }

            if (!Enum.IsDefined(typeof(ItemRarity), card.rarity))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "rarity", "RARITY_INVALID",
                    $"유효하지 않은 ItemRarity 값입니다: {(int)card.rarity} (Common=1~Unique=3만 허용)"));
            }

            if (!Enum.IsDefined(typeof(ItemObtainSource), card.obtainSource))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "obtainSource", "OBTAIN_SOURCE_INVALID",
                    $"유효하지 않은 ItemObtainSource 값입니다: {(int)card.obtainSource}"));
            }

            if (card.targetMinDistance > card.targetMaxDistance)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "targetMinDistance", "DIST_RANGE_INVALID",
                    $"최소 사거리({card.targetMinDistance})가 최대 사거리({card.targetMaxDistance})보다 큽니다."));
            }

            if (card.minTargetCount > card.targetCount)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "minTargetCount", "TARGET_COUNT_INVALID",
                    $"최소 타깃 수({card.minTargetCount})가 최대 타깃 수({card.targetCount})보다 큽니다."));
            }

            // 3. VFX 유효성
            if (!string.IsNullOrWhiteSpace(card.vfxPreset) && !CombatVFXPresetUtility.TryParsePreset(card.vfxPreset, out _))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "vfxPreset", "VFX_PRESET_INVALID",
                    $"유효하지 않은 vfxPreset입니다: '{card.vfxPreset}'"));
            }

            if (!string.IsNullOrWhiteSpace(card.vfxColor) && !CombatVFXPresetUtility.TryParseColor(card.vfxColor, out _))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "vfxColor", "VFX_COLOR_INVALID",
                    $"유효하지 않은 HTML 색상 형식(vfxColor)입니다: '{card.vfxColor}'"));
            }

            // 4. EffectArea / Pattern 구문
            ValidateEffectAreaList(card.additionalEffectAreaList, "additionalEffectAreaList", issues);

            // 5. 카드 태그 정합성 (Core: Error / User: Warning)
            HashSet<string> validTags = _repo.GetMergedCardTagsUpToMod(record.ModId);
            ValidationSeverity tagSeverity = isCore ? ValidationSeverity.Error : ValidationSeverity.Warning;
            if (card.defaultTags != null)
            {
                for (int i = 0; i < card.defaultTags.Count; i++)
                {
                    string tag = card.defaultTags[i];
                    if (!string.IsNullOrEmpty(tag) && !validTags.Contains(tag))
                    {
                        issues.Add(new ValidationIssue(tagSeverity, "defaultTags", "TAG_MISSING",
                            $"defaultTags의 태그 '{tag}'가 Scripts/CardTags/*.lua에 존재하지 않습니다."));
                    }
                }
            }

            // 6. specialUpgrades 검증
            if (card.specialUpgrades != null)
            {
                var seenUpgradeIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < card.specialUpgrades.Count; i++)
                {
                    CardUpgradeOptionData opt = card.specialUpgrades[i];
                    string fieldPrefix = $"specialUpgrades[{i}]";
                    if (opt == null || string.IsNullOrWhiteSpace(opt.upgradeId))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, fieldPrefix, "SPECIAL_UPGRADE_ID_EMPTY",
                            $"{fieldPrefix}.upgradeId가 비어 있습니다."));
                        continue;
                    }

                    if (!seenUpgradeIds.Add(opt.upgradeId))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, fieldPrefix, "SPECIAL_UPGRADE_ID_DUP",
                            $"specialUpgrades 내에 중복된 upgradeId가 존재합니다: '{opt.upgradeId}'"));
                    }

                    ValidateEffectAreaList(opt.overrideEffectAreaList, $"{fieldPrefix}.overrideEffectAreaList", issues);

                    if (opt.addTags != null)
                    {
                        for (int t = 0; t < opt.addTags.Count; t++)
                        {
                            string tag = opt.addTags[t];
                            if (!string.IsNullOrEmpty(tag) && !validTags.Contains(tag))
                            {
                                issues.Add(new ValidationIssue(tagSeverity, $"{fieldPrefix}.addTags", "UPGRADE_TAG_MISSING",
                                    $"{fieldPrefix}.addTags의 태그 '{tag}'가 Scripts/CardTags/*.lua에 존재하지 않습니다."));
                            }
                        }
                    }
                }
            }

            // 7. 짝 Lua 스크립트 / 아이콘 존재 여부 및 정적 Lua 린트
            if (!string.IsNullOrEmpty(card.cardName))
            {
                string luaPath = _repo.ResolveCardLuaPath(record.ModId, card.cardName, out bool luaExists, out bool isCaseMismatch, out string actualBaseName);
                string overrideText = ResolveLuaOverrideText(luaContentOverrideProvider, luaPath);
                if (!luaExists && overrideText == null)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "luaScript", "LUA_MISSING",
                        $"짝 Lua 스크립트가 없습니다: {Path.GetFileName(luaPath)} (저장 시 템플릿 생성 옵션 사용 가능)"));
                }
                else
                {
                    string luaText = overrideText ?? ReadLuaSafely(luaPath);
                    var lintCtx = new LuaLintContext
                    {
                        Kind = ModLuaScriptKind.Card,
                        ModId = record.ModId,
                        FieldKeyPrefix = "luaScript",
                        ExpectedBaseName = card.cardName,
                        ActualDiskBaseName = actualBaseName,
                        IsCaseMismatch = isCaseMismatch
                    };
                    issues.AddRange(_luaLinter.Lint(luaText, lintCtx));
                }

                _repo.ResolveCardIconPath(record.ModId, card.cardName, out bool isFallbackDefault);
                if (isFallbackDefault)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "icon", "ICON_MISSING",
                        $"전용 카드 아이콘(Icons/Cards/{card.cardName}.png)이 없어 Default.png로 폴백됩니다."));
                }
            }

            // 8. 적 카드 obtainSource 경고
            if (!string.IsNullOrEmpty(card.cardName) &&
                card.cardName.StartsWith(CardTabClassifier.EnemyCardPrefix, StringComparison.Ordinal) &&
                card.obtainSource != ItemObtainSource.TestOnly)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Warning, "obtainSource", "ENEMY_CARD_OBTAIN_SOURCE",
                    $"'{CardTabClassifier.EnemyCardPrefix}' 접두사 카드의 obtainSource가 TestOnly가 아닙니다({card.obtainSource}). 보상/상점 풀 유입 위험이 있습니다."));
            }

            // 9. 설명 템플릿 / 리치 토큰 힌트
            ValidateDescriptionTokens(card, record.ModId, validTags, issues);

            return issues;
        }

        public List<ValidationIssue> ValidateUnit(ModRecord<NPCUnitData> record, Func<string, string> luaContentOverrideProvider = null)
        {
            var issues = new List<ValidationIssue>();
            if (record == null || record.Data == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "unitId", "UNIT_NULL", "유닛 데이터가 null입니다."));
                return issues;
            }

            NPCUnitData unit = record.Data;

            // 1. ID / 중복 / 파일명
            if (!IsValidIdSyntax(unit.unitId, out string idReason))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "unitId", "ID_INVALID", idReason));
            }
            else
            {
                if (_repo.HasDuplicateIdInMod(record.ModId, isCard: false, unit.unitId, excludeId: record.Id))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "unitId", "ID_DUPLICATE",
                        $"동일 모드({record.ModId}) 내에 대소문자 구분 없이 중복되는 유닛 ID가 존재합니다: '{unit.unitId}'"));
                }

                if (!record.IsNewUnsaved && !string.IsNullOrEmpty(record.FilePath))
                {
                    string baseName = Path.GetFileNameWithoutExtension(record.FilePath);
                    if (!string.Equals(baseName, unit.unitId, StringComparison.Ordinal))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, "unitId", "FILENAME_MISMATCH",
                            $"디스크 파일명('{baseName}')과 내부 unitId('{unit.unitId}')이 일치하지 않습니다."));
                    }
                }
            }

            // 2. 스탯 / 골드 범위 오류
            if (unit.characterStat == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "characterStat", "STAT_NULL", "characterStat이 null입니다."));
            }
            else
            {
                if (unit.characterStat.maxHealth <= 0f)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "characterStat.maxHealth", "MAX_HEALTH_INVALID",
                        "maxHealth는 0보다 커야 합니다."));
                }

                if (unit.characterStat.maxStamina < Character.MinMaxStamina)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Info, "characterStat.maxStamina", "STAMINA_FLOOR_CLAMP",
                        $"maxStamina({unit.characterStat.maxStamina})는 런타임에 최소 4로 클램핑됩니다."));
                }

                if (unit.characterStat.staminaRegenPerSecond < Character.MinStaminaRegenPerSecond)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Info, "characterStat.staminaRegenPerSecond", "REGEN_FLOOR_CLAMP",
                        $"staminaRegenPerSecond({unit.characterStat.staminaRegenPerSecond})는 런타임에 최소 0.5로 클램핑됩니다."));
                }
            }

            if (unit.minDropGoldAmount > unit.maxDropGoldAmount)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "minDropGoldAmount", "GOLD_RANGE_INVALID",
                    $"최소 드롭 골드({unit.minDropGoldAmount})가 최대 드롭 골드({unit.maxDropGoldAmount})보다 큽니다."));
            }

            // 3. 짝 AI Lua 스크립트 존재 여부 및 정적 Lua 린트
            if (!string.IsNullOrEmpty(unit.unitId))
            {
                string luaPath = _repo.ResolveUnitLuaPath(record.ModId, unit.unitId, out bool luaExists, out bool isCaseMismatch, out string actualBaseName);
                string overrideText = ResolveLuaOverrideText(luaContentOverrideProvider, luaPath);
                if (!luaExists && overrideText == null)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "luaScript", "LUA_MISSING",
                        $"대응 AI Lua 스크립트가 없습니다: Scripts/NPCs|Enemies/{Path.GetFileName(luaPath)}"));
                }
                else
                {
                    string luaText = overrideText ?? ReadLuaSafely(luaPath);
                    var lintCtx = new LuaLintContext
                    {
                        Kind = ModLuaScriptKind.Unit,
                        ModId = record.ModId,
                        FieldKeyPrefix = "luaScript",
                        ExpectedBaseName = unit.unitId,
                        ActualDiskBaseName = actualBaseName,
                        IsCaseMismatch = isCaseMismatch
                    };
                    issues.AddRange(_luaLinter.Lint(luaText, lintCtx));
                }
            }

            // 4. Addressables 프리팹 계약 검증 (Warning)
            if (_prefabValidator != null)
            {
                string effectiveAddress = !string.IsNullOrWhiteSpace(unit.prefabAddress)
                    ? unit.prefabAddress.Trim()
                    : (unit.unitId ?? string.Empty);

                if (!string.IsNullOrEmpty(effectiveAddress))
                {
                    PrefabValidationResult res = _prefabValidator.ValidateUnitPrefab(effectiveAddress);
                    if (!res.IsValid)
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, "prefabAddress", "PREFAB_INVALID",
                            $"프리팹 주소 '{effectiveAddress}' 검증 경고: {res.Message}"));
                    }
                }
            }

            return issues;
        }

        public List<ValidationIssue> ValidateDialogue(ModRecord<DialogueData> record, Func<string, string> luaContentOverrideProvider = null)
        {
            var issues = new List<ValidationIssue>();
            if (record == null || record.Data == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "dialogueID", "DIALOGUE_NULL", "다이얼로그 데이터가 null입니다."));
                return issues;
            }

            DialogueData dialogue = record.Data;

            // 1. dialogueID 구문 / 중복 / 파일명 일치
            if (!IsValidIdSyntax(dialogue.dialogueID, out string idReason))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "dialogueID", "ID_INVALID", idReason));
            }
            else
            {
                if (_repo.HasDuplicateDialogueIdInMod(record.ModId, dialogue.dialogueID, excludeId: record.Id))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "dialogueID", "ID_DUPLICATE",
                        $"동일 모드({record.ModId}) 내에 대소문자 구분 없이 중복되는 dialogueID가 존재합니다: '{dialogue.dialogueID}'"));
                }

                if (!record.IsNewUnsaved && !string.IsNullOrEmpty(record.FilePath))
                {
                    string baseName = Path.GetFileNameWithoutExtension(record.FilePath);
                    if (!string.Equals(baseName, dialogue.dialogueID, StringComparison.Ordinal))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, "dialogueID", "FILENAME_MISMATCH",
                            $"디스크 파일명('{baseName}')과 내부 dialogueID('{dialogue.dialogueID}')이 일치하지 않습니다."));
                    }
                }
            }

            // 2. 노드 ID 빈값 / 중복 검사 및 맵 구축
            var nodeMap = new Dictionary<string, DialogueNode>(StringComparer.Ordinal);
            var duplicateNodeIds = new HashSet<string>(StringComparer.Ordinal);
            List<DialogueNode> nodes = dialogue.nodes ?? new List<DialogueNode>();

            for (int i = 0; i < nodes.Count; i++)
            {
                DialogueNode node = nodes[i];
                if (node == null) continue;

                if (string.IsNullOrWhiteSpace(node.nodeID))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, $"nodes[{i}].nodeID", "NODE_ID_EMPTY",
                        $"nodes[{i}]의 nodeID가 비어 있습니다."));
                    continue;
                }

                if (nodeMap.ContainsKey(node.nodeID))
                {
                    if (duplicateNodeIds.Add(node.nodeID))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, $"node:{node.nodeID}", "NODE_ID_DUPLICATE",
                            $"동일 YAML 내에 중복된 nodeID가 존재합니다: '{node.nodeID}'"));
                    }
                }
                else
                {
                    nodeMap[node.nodeID] = node;
                }
            }

            // 3. startNodeID 필수 및 존재 여부
            if (string.IsNullOrWhiteSpace(dialogue.startNodeID))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "startNodeID", "START_NODE_MISSING",
                    "startNodeID가 비어 있습니다."));
            }
            else if (!nodeMap.ContainsKey(dialogue.startNodeID))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "startNodeID", "START_NODE_NOT_FOUND",
                    $"startNodeID '{dialogue.startNodeID}'에 해당하는 노드가 nodes[]에 존재하지 않습니다."));
            }

            // 4. 각 노드의 lines / choices 참조 및 Choice Lua 검사
            for (int i = 0; i < nodes.Count; i++)
            {
                DialogueNode node = nodes[i];
                if (node == null) continue;

                string nodeKey = !string.IsNullOrWhiteSpace(node.nodeID) ? $"node:{node.nodeID}" : $"nodes[{i}]";

                if (node.lines == null || node.lines.Count == 0)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, nodeKey, "NODE_LINES_EMPTY",
                        $"노드 '{node.nodeID}'의 대사(lines[])가 비어 있습니다."));
                }

                if (node.choices == null) continue;
                for (int c = 0; c < node.choices.Count; c++)
                {
                    ChoiceData choice = node.choices[c];
                    if (choice == null) continue;

                    string choiceKey = $"{nodeKey}.choice[{c}]";
                    string nextId = choice.nextNodeID ?? string.Empty;

                    if (!string.IsNullOrEmpty(nextId))
                    {
                        if (string.Equals(nextId, LegacyEndDialogueToken, StringComparison.Ordinal))
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Warning, choiceKey, "LEGACY_END_DIALOGUE",
                                $"노드 '{node.nodeID}' 선택지[{c}]가 레거시 종료 토큰 '{LegacyEndDialogueToken}'을 사용합니다. 빈 문자열(\"\") 사용을 권장합니다."));
                        }
                        else if (!nodeMap.ContainsKey(nextId))
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Error, choiceKey, "BROKEN_NEXT_NODE",
                                $"노드 '{node.nodeID}' 선택지[{c}]의 nextNodeID '{nextId}' 대상 노드가 존재하지 않습니다."));
                        }
                    }

                    string rawLua = (choice.luaScript ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(rawLua))
                    {
                        bool hasExt = rawLua.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);
                        bool hasPathSep = rawLua.IndexOf('/') >= 0 || rawLua.IndexOf('\\') >= 0;
                        if (hasExt || hasPathSep)
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Warning, choiceKey, "CHOICE_LUA_FORMAT",
                                $"노드 '{node.nodeID}' 선택지[{c}]의 luaScript '{rawLua}'에 확장자(.lua) 또는 경로 구분자가 포함되어 있습니다. Core 관례에 따라 확장자 없는 파일명(예: Forge_Upgrade)만 기재하세요."));
                        }

                        string normalizedLuaName = NormalizeChoiceLuaScriptName(rawLua);
                        string choiceLuaPath = _repo.ResolveChoiceLuaPath(record.ModId, normalizedLuaName, out bool luaExists, out bool isCaseMismatch, out string actualBaseName);
                        string overrideText = ResolveLuaOverrideText(luaContentOverrideProvider, choiceLuaPath);
                        if (!luaExists && overrideText == null)
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Warning, choiceKey, "CHOICE_LUA_MISSING",
                                $"노드 '{node.nodeID}' 선택지[{c}]의 Choice Lua 스크립트 'Scripts/Choices/{normalizedLuaName}.lua'를 찾을 수 없습니다."));
                        }
                        else
                        {
                            string luaText = overrideText ?? ReadLuaSafely(choiceLuaPath);
                            var lintCtx = new LuaLintContext
                            {
                                Kind = ModLuaScriptKind.Choice,
                                ModId = record.ModId,
                                FieldKeyPrefix = $"{choiceKey}.luaScript",
                                ExpectedBaseName = normalizedLuaName,
                                ActualDiskBaseName = actualBaseName,
                                IsCaseMismatch = isCaseMismatch,
                                OwnerDialogue = dialogue
                            };
                            issues.AddRange(_luaLinter.Lint(luaText, lintCtx));
                        }
                    }
                }
            }

            // 5. 도달 불가 고립 노드 검사 (startNodeID + ExternalEntryNodeIds + 라우터 overrideStartNodeID에서 BFS, 순환 방어)
            HashSet<string> effectiveExternalEntries = GetEffectiveExternalEntryNodeIds(record.ModId, dialogue.dialogueID);
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();

            if (!string.IsNullOrWhiteSpace(dialogue.startNodeID) && nodeMap.ContainsKey(dialogue.startNodeID))
            {
                reachable.Add(dialogue.startNodeID);
                queue.Enqueue(dialogue.startNodeID);
            }

            foreach (string extId in effectiveExternalEntries)
            {
                if (nodeMap.ContainsKey(extId) && reachable.Add(extId))
                {
                    queue.Enqueue(extId);
                }
            }

            while (queue.Count > 0)
            {
                string currentId = queue.Dequeue();
                if (!nodeMap.TryGetValue(currentId, out DialogueNode current) || current.choices == null)
                {
                    continue;
                }

                for (int c = 0; c < current.choices.Count; c++)
                {
                    ChoiceData choice = current.choices[c];
                    if (choice == null || string.IsNullOrEmpty(choice.nextNodeID)) continue;
                    if (nodeMap.ContainsKey(choice.nextNodeID) && reachable.Add(choice.nextNodeID))
                    {
                        queue.Enqueue(choice.nextNodeID);
                    }
                }
            }

            var reportedOrphans = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < nodes.Count; i++)
            {
                DialogueNode node = nodes[i];
                if (node == null || string.IsNullOrWhiteSpace(node.nodeID)) continue;

                if (!reachable.Contains(node.nodeID) &&
                    !effectiveExternalEntries.Contains(node.nodeID) &&
                    reportedOrphans.Add(node.nodeID))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, $"node:{node.nodeID}", "ORPHAN_NODE",
                        $"노드 '{node.nodeID}'은(는) startNodeID('{dialogue.startNodeID}')에서 도달할 수 없는 고립 노드입니다."));
                }
            }

            return issues;
        }

        public List<ValidationIssue> ValidateNarrativeFlag(ModRecord<NarrativeFlagData> record)
        {
            var issues = new List<ValidationIssue>();
            if (record == null || record.Data == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "flagId", "FLAG_NULL", "서사 플래그 데이터가 null입니다."));
                return issues;
            }

            NarrativeFlagData flag = record.Data;
            if (!IsValidIdSyntax(flag.flagId, out string idReason))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "flagId", "ID_INVALID", idReason));
            }
            else
            {
                if (_repo.HasDuplicateNarrativeFlagIdInMod(record.ModId, flag.flagId, excludeId: record.Id))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "flagId", "ID_DUPLICATE",
                        $"동일 모드({record.ModId}) 내에 대소문자 구분 없이 중복되는 플래그 ID가 존재합니다: '{flag.flagId}'"));
                }

                if (!record.IsNewUnsaved && !string.IsNullOrEmpty(record.FilePath))
                {
                    string baseName = Path.GetFileNameWithoutExtension(record.FilePath);
                    if (!string.Equals(baseName, flag.flagId, StringComparison.Ordinal))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, "flagId", "FILENAME_MISMATCH",
                            $"디스크 파일명('{baseName}')과 내부 flagId('{flag.flagId}')이 일치하지 않습니다."));
                    }
                }
            }

            if (!Enum.IsDefined(typeof(NarrativeFlagValueType), flag.valueType))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "valueType", "FLAG_TYPE_INVALID",
                    $"유효하지 않은 NarrativeFlagValueType 값입니다: {(int)flag.valueType}"));
            }

            return issues;
        }

        public List<ValidationIssue> ValidateDialogueRoute(ModRecord<DialogueRouteData> record, Func<string, string> luaContentOverrideProvider = null)
        {
            var issues = new List<ValidationIssue>();
            if (record == null || record.Data == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "routeId", "ROUTE_NULL", "대화 라우트 데이터가 null입니다."));
                return issues;
            }

            DialogueRouteData route = record.Data;

            // 1. routeId 검증
            if (!IsValidIdSyntax(route.routeId, out string idReason))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "routeId", "ID_INVALID", idReason));
            }
            else
            {
                if (_repo.HasDuplicateDialogueRouteIdInMod(record.ModId, route.routeId, excludeId: record.Id))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "routeId", "ID_DUPLICATE",
                        $"동일 모드({record.ModId}) 내에 대소문자 구분 없이 중복되는 라우트 ID가 존재합니다: '{route.routeId}'"));
                }

                if (!record.IsNewUnsaved && !string.IsNullOrEmpty(record.FilePath))
                {
                    string baseName = Path.GetFileNameWithoutExtension(record.FilePath);
                    if (!string.Equals(baseName, route.routeId, StringComparison.Ordinal))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, "routeId", "FILENAME_MISMATCH",
                            $"디스크 파일명('{baseName}')과 내부 routeId('{route.routeId}')이 일치하지 않습니다."));
                    }
                }
            }

            // 2. targetKey 필수
            if (string.IsNullOrWhiteSpace(route.targetKey))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "targetKey", "ROUTE_TARGET_EMPTY",
                    "targetKey(예: Hideout_Ascetic, Restore_Bonfire_Data)가 비어 있습니다."));
            }

            // 3. dialogueID 및 overrideStartNodeID 존재 검증
            Dictionary<string, DialogueData> mergedDialogues = _repo.GetMergedDialoguesUpToMod(record.ModId);
            DialogueData targetDialogue = null;
            if (string.IsNullOrWhiteSpace(route.dialogueID))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "dialogueID", "ROUTE_DIALOGUE_EMPTY",
                    "연결할 dialogueID가 비어 있습니다."));
            }
            else if (!mergedDialogues.TryGetValue(route.dialogueID.Trim(), out targetDialogue) || targetDialogue == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "dialogueID", "ROUTE_DIALOGUE_MISSING",
                    $"dialogueID '{route.dialogueID}'를 합산 Dialogue DB에서 찾을 수 없습니다."));
            }
            else if (!string.IsNullOrWhiteSpace(route.overrideStartNodeID))
            {
                string overrideNode = route.overrideStartNodeID.Trim();
                bool foundNode = false;
                if (targetDialogue.nodes != null)
                {
                    for (int n = 0; n < targetDialogue.nodes.Count; n++)
                    {
                        if (targetDialogue.nodes[n] != null &&
                            string.Equals(targetDialogue.nodes[n].nodeID, overrideNode, StringComparison.Ordinal))
                        {
                            foundNode = true;
                            break;
                        }
                    }
                }

                if (!foundNode)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "overrideStartNodeID", "ROUTE_OVERRIDE_NODE_MISSING",
                        $"overrideStartNodeID '{overrideNode}'가 대상 대화 '{route.dialogueID}'에 존재하지 않습니다."));
                }
            }

            // 4. conditions[] 검증 (NarrativeConditionRegistry 메타데이터 기반)
            Dictionary<string, NarrativeFlagData> mergedFlags = _repo.GetMergedNarrativeFlagsUpToMod(record.ModId);
            HashSet<string> mergedRelics = _repo.GetMergedRelicIdsUpToMod(record.ModId);
            HashSet<string> mergedCards = _repo.GetMergedCardIdsUpToMod(record.ModId);

            if (route.conditions != null)
            {
                for (int i = 0; i < route.conditions.Count; i++)
                {
                    NarrativeConditionData cond = route.conditions[i];
                    if (cond == null) continue;
                    string prefix = $"conditions[{i}]";

                    switch (cond.source)
                    {
                        case NarrativeConditionSource.DynamicQuery:
                        {
                            if (string.IsNullOrWhiteSpace(cond.key) ||
                                !NarrativeConditionRegistry.TryGetDefinition(cond.key, out NarrativeConditionDefinition def))
                            {
                                issues.Add(new ValidationIssue(ValidationSeverity.Error, prefix, "DYNAMIC_QUERY_UNKNOWN",
                                    $"{prefix}: 미등록 동적 상태 조건 키 '{cond.key}'입니다."));
                            }
                            else
                            {
                                if (def.RequiresTargetId)
                                {
                                    if (string.IsNullOrWhiteSpace(cond.targetId))
                                    {
                                        issues.Add(new ValidationIssue(ValidationSeverity.Error, prefix, "DYNAMIC_QUERY_TARGET_EMPTY",
                                            $"{prefix}: 동적 조건 '{def.Key}'은(는) targetId({def.TargetKind}) 지정이 필요합니다."));
                                    }
                                    else if (def.TargetKind == NarrativeConditionTargetKind.RelicId &&
                                             mergedRelics.Count > 0 && !mergedRelics.Contains(cond.targetId.Trim()))
                                    {
                                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "DYNAMIC_QUERY_RELIC_MISSING",
                                            $"{prefix}: 유물 ID '{cond.targetId}'를 합산 Relic DB에서 찾을 수 없습니다."));
                                    }
                                    else if (def.TargetKind == NarrativeConditionTargetKind.CardId &&
                                             mergedCards.Count > 0 && !mergedCards.Contains(cond.targetId.Trim()))
                                    {
                                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "DYNAMIC_QUERY_CARD_MISSING",
                                            $"{prefix}: 카드 ID '{cond.targetId}'를 합산 Card DB에서 찾을 수 없습니다."));
                                    }
                                }

                                if (def.ValueSuggestionKind == NarrativeConditionTargetKind.WeaponClass)
                                {
                                    if (string.IsNullOrWhiteSpace(cond.stringValue))
                                    {
                                        issues.Add(new ValidationIssue(ValidationSeverity.Error, prefix, "DYNAMIC_QUERY_VALUE_EMPTY",
                                            $"{prefix}: 동적 조건 '{def.Key}'은(는) 비교할 무기군(stringValue) 지정이 필요합니다."));
                                    }
                                    else
                                    {
                                        string candidate = WeaponClassRegistry.NormalizeKey(cond.stringValue);
                                        List<string> mergedWeaponClasses = _repo.GetMergedWeaponClassesUpToMod(record.ModId);
                                        bool isKnown = mergedWeaponClasses.Exists(wc =>
                                            string.Equals(wc, candidate, StringComparison.OrdinalIgnoreCase)) ||
                                            WeaponClassRegistry.IsRegistered(candidate);
                                        if (!isKnown)
                                        {
                                            issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "DYNAMIC_QUERY_WEAPON_CLASS_INVALID",
                                                $"{prefix}: 무기군 '{cond.stringValue}'이(가) 등록된 WeaponClass 목록(YAML/WeaponClasses)에 정의되어 있지 않습니다."));
                                        }
                                    }
                                }
                            }
                            break;
                        }

                        case NarrativeConditionSource.FlagBool:
                        case NarrativeConditionSource.FlagInt:
                        {
                            if (string.IsNullOrWhiteSpace(cond.key))
                            {
                                issues.Add(new ValidationIssue(ValidationSeverity.Error, prefix, "FLAG_KEY_EMPTY",
                                    $"{prefix}: 저장형 플래그 ID(key)가 비어 있습니다."));
                            }
                            else if (!mergedFlags.TryGetValue(cond.key.Trim(), out NarrativeFlagData flagDef) || flagDef == null)
                            {
                                issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "FLAG_UNREGISTERED",
                                    $"{prefix}: 플래그 '{cond.key}'가 YAML/NarrativeFlags에 정의되어 있지 않습니다."));
                            }
                            else
                            {
                                bool expectInt = cond.source == NarrativeConditionSource.FlagInt;
                                bool isInt = flagDef.valueType == NarrativeFlagValueType.Int;
                                if (expectInt != isInt)
                                {
                                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "FLAG_TYPE_MISMATCH",
                                        $"{prefix}: 플래그 '{cond.key}' 정의 타입({flagDef.valueType})과 조건 소스({cond.source})가 다릅니다."));
                                }
                            }
                            break;
                        }

                        case NarrativeConditionSource.SeenDialogue:
                        {
                            string dlgId = !string.IsNullOrWhiteSpace(cond.targetId) ? cond.targetId.Trim() : (cond.key ?? string.Empty).Trim();
                            if (string.IsNullOrEmpty(dlgId))
                            {
                                issues.Add(new ValidationIssue(ValidationSeverity.Error, prefix, "SEEN_DIALOGUE_EMPTY",
                                    $"{prefix}: 열람 이력을 확인할 dialogueID가 비어 있습니다."));
                            }
                            else if (!mergedDialogues.ContainsKey(dlgId))
                            {
                                issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "SEEN_DIALOGUE_MISSING",
                                    $"{prefix}: 열람 대상 dialogueID '{dlgId}'를 합산 Dialogue DB에서 찾을 수 없습니다."));
                            }
                            break;
                        }
                    }
                }
            }

            // 5. luaPredicate 검증 (선택적 탈출구)
            string rawPred = (route.luaPredicate ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(rawPred))
            {
                bool hasExt = rawPred.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);
                bool hasPathSep = rawPred.IndexOf('/') >= 0 || rawPred.IndexOf('\\') >= 0;
                if (hasExt || hasPathSep)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "luaPredicate", "PREDICATE_LUA_FORMAT",
                        $"luaPredicate '{rawPred}'에는 확장자/경로 없이 스크립트 이름만 기재하세요."));
                }

                string normPred = NormalizeChoiceLuaScriptName(rawPred);
                string predLuaPath = _repo.ResolvePredicateLuaPath(record.ModId, normPred, out bool exists, out bool isCaseMismatch, out string actualBaseName);
                string overrideText = ResolveLuaOverrideText(luaContentOverrideProvider, predLuaPath);
                if (!exists && overrideText == null)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "luaPredicate", "PREDICATE_LUA_MISSING",
                        $"Predicate Lua 스크립트 'Scripts/Predicates/{normPred}.lua'를 찾을 수 없습니다."));
                }
                else
                {
                    string luaText = overrideText ?? ReadLuaSafely(predLuaPath);
                    var lintCtx = new LuaLintContext
                    {
                        Kind = ModLuaScriptKind.Predicate,
                        ModId = record.ModId,
                        FieldKeyPrefix = "luaPredicate",
                        ExpectedBaseName = normPred,
                        ActualDiskBaseName = actualBaseName,
                        IsCaseMismatch = isCaseMismatch
                    };
                    issues.AddRange(_luaLinter.Lint(luaText, lintCtx));
                }
            }

            // 6. onCompleteSetFlags[] 검증
            if (route.onCompleteSetFlags != null)
            {
                for (int i = 0; i < route.onCompleteSetFlags.Count; i++)
                {
                    NarrativeFlagMutationData mut = route.onCompleteSetFlags[i];
                    if (mut == null) continue;
                    string prefix = $"onCompleteSetFlags[{i}]";

                    if (string.IsNullOrWhiteSpace(mut.flagId))
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Error, prefix, "MUTATION_FLAG_EMPTY",
                            $"{prefix}.flagId가 비어 있습니다."));
                    }
                    else if (mut.operation == NarrativeFlagMutationOp.MarkSeen)
                    {
                        string dlgId = mut.flagId.Trim();
                        if (!mergedDialogues.ContainsKey(dlgId))
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "MUTATION_SEEN_DIALOGUE_MISSING",
                                $"{prefix}: 열람 기록 대상 dialogueID '{dlgId}'를 합산 Dialogue DB에서 찾을 수 없습니다."));
                        }
                    }
                    else if (!mergedFlags.TryGetValue(mut.flagId.Trim(), out NarrativeFlagData flagDef) || flagDef == null)
                    {
                        issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "MUTATION_FLAG_UNREGISTERED",
                            $"{prefix}: 플래그 '{mut.flagId}'가 YAML/NarrativeFlags에 정의되어 있지 않습니다."));
                    }
                    else
                    {
                        bool opExpectsInt = mut.operation == NarrativeFlagMutationOp.SetInt ||
                                            mut.operation == NarrativeFlagMutationOp.AddInt;
                        bool flagIsInt = flagDef.valueType == NarrativeFlagValueType.Int;
                        if (opExpectsInt != flagIsInt)
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Warning, prefix, "MUTATION_FLAG_TYPE_MISMATCH",
                                $"{prefix}: 플래그 '{mut.flagId}' 정의 타입({flagDef.valueType})과 변이 연산({mut.operation})이 다릅니다."));
                        }
                    }
                }
            }

            return issues;
        }

        private static string ResolveLuaOverrideText(Func<string, string> provider, string luaPath)
        {
            if (provider == null || string.IsNullOrEmpty(luaPath)) return null;
            return provider(luaPath);
        }

        private string ReadLuaSafely(string luaPath)
        {
            if (string.IsNullOrEmpty(luaPath) || !_repo.FileSystem.FileExists(luaPath))
            {
                return string.Empty;
            }

            try
            {
                return _repo.FileSystem.ReadAllText(luaPath);
            }
            catch
            {
                return string.Empty;
            }
        }

        public static string NormalizeChoiceLuaScriptName(string rawLuaScript)
        {
            if (string.IsNullOrWhiteSpace(rawLuaScript)) return string.Empty;
            string s = rawLuaScript.Trim().Replace('\\', '/');
            int lastSlash = s.LastIndexOf('/');
            if (lastSlash >= 0)
            {
                s = s.Substring(lastSlash + 1);
            }
            if (s.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            return s.Trim();
        }

        public static bool HasErrors(IReadOnlyList<ValidationIssue> issues)
        {
            if (issues == null) return false;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i] != null && issues[i].Severity == ValidationSeverity.Error)
                {
                    return true;
                }
            }
            return false;
        }

        private static void ValidateEffectAreaList(List<EffectArea> areas, string fieldPrefix, List<ValidationIssue> issues)
        {
            if (areas == null) return;

            for (int i = 0; i < areas.Count; i++)
            {
                EffectArea area = areas[i];
                if (area == null) continue;

                string areaField = $"{fieldPrefix}[{i}]";
                if (string.IsNullOrWhiteSpace(area.areaType) || !ValidAreaTypes.Contains(area.areaType))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, $"{areaField}.areaType", "AREA_TYPE_INVALID",
                        $"{areaField}.areaType '{area.areaType}'은(는) 허용되지 않습니다. (표준 8종 + WholeMap)"));
                    continue;
                }

                if (string.Equals(area.areaType, "Pattern", StringComparison.Ordinal) && area.pattern != null)
                {
                    for (int p = 0; p < area.pattern.Count; p++)
                    {
                        string entry = area.pattern[p];
                        if (!TryParseAxialPatternOffset(entry, out _, out _))
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Error, $"{areaField}.pattern[{p}]", "PATTERN_SYNTAX_INVALID",
                                $"{areaField}.pattern[{p}] 값 '{entry}'이(가) 'dq, dr' 정수 쌍 형식이 아닙니다."));
                        }
                    }
                }
            }
        }

        private void ValidateDescriptionTokens(CardData card, string modId, HashSet<string> validTags, List<ValidationIssue> issues)
        {
            if (string.IsNullOrEmpty(card.description)) return;

            MatchCollection valueMatches = ValueTokenRegex.Matches(card.description);
            var checkedKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < valueMatches.Count; i++)
            {
                string key = valueMatches[i].Groups[1].Value;
                if (!checkedKeys.Add(key)) continue;

                if (card.baseValues == null || !card.baseValues.ContainsKey(key))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Info, "description", "TOKEN_VALUE_MISSING",
                        $"설명 템플릿의 '{{{key}}}' 키가 baseValues에 정의되어 있지 않습니다."));
                }
            }

            HashSet<string> validEffects = _repo.GetMergedEffectIdsUpToMod(modId);
            HashSet<string> validKeywords = _repo.GetMergedKeywordIdsUpToMod(modId);

            MatchCollection richMatches = RichTokenRegex.Matches(card.description);
            var checkedRich = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < richMatches.Count; i++)
            {
                string kind = richMatches[i].Groups[1].Value.ToLowerInvariant();
                string tokenId = richMatches[i].Groups[2].Value;
                string composite = $"{kind}.{tokenId}";
                if (!checkedRich.Add(composite)) continue;

                bool exists = kind switch
                {
                    "effect" => validEffects.Contains(tokenId),
                    "keyword" => validKeywords.Contains(tokenId),
                    "cardtag" => validTags.Contains(tokenId),
                    _ => true
                };

                if (!exists)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "description", "RICH_TOKEN_MISSING",
                        $"설명 내 리치 토큰 '[{composite}]'을(를) 합산 DB에서 찾을 수 없습니다."));
                }
            }
        }
    }
}
