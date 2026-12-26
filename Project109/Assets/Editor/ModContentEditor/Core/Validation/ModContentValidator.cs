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
        /// 런타임 외부 진입점(예: InteractableObject/RestoreBonfire의 USED 노드)으로 허용되는 노드 ID 목록입니다.
        /// 향후 [179] 진행도 플래그 시스템 확장 지점으로 사용됩니다.
        /// </summary>
        public static readonly HashSet<string> ExternalEntryNodeIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "USED"
        };

        public const string LegacyEndDialogueToken = "END_DIALOGUE";

        private static readonly char[] ForbiddenIdChars = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

        private static readonly Regex ValueTokenRegex = new Regex(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);
        private static readonly Regex RichTokenRegex = new Regex(@"\[(effect|keyword|cardtag)\.([^\]]+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly ModWorkspaceRepository _repo;
        private readonly IPrefabAddressValidator _prefabValidator;

        public ModContentValidator(ModWorkspaceRepository repo, IPrefabAddressValidator prefabValidator = null)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _prefabValidator = prefabValidator;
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

        public List<ValidationIssue> ValidateCard(ModRecord<CardData> record)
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

            if (!Enum.IsDefined(typeof(CardRarity), card.rarity))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "rarity", "RARITY_INVALID",
                    $"유효하지 않은 CardRarity 값입니다: {(int)card.rarity} (Common=1~Unique=4만 허용)"));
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

            // 7. 짝 Lua 스크립트 / 아이콘 존재 여부 (Warning)
            if (!string.IsNullOrEmpty(card.cardName))
            {
                string luaPath = _repo.ResolveCardLuaPath(record.ModId, card.cardName, out bool luaExists);
                if (!luaExists)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "luaScript", "LUA_MISSING",
                        $"짝 Lua 스크립트가 없습니다: {Path.GetFileName(luaPath)} (저장 시 템플릿 생성 옵션 사용 가능)"));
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

        public List<ValidationIssue> ValidateUnit(ModRecord<NPCUnitData> record)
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

                if (unit.characterStat.maxStamina < 40f)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Info, "characterStat.maxStamina", "STAMINA_FLOOR_CLAMP",
                        $"maxStamina({unit.characterStat.maxStamina})는 런타임에 최소 40으로 클램핑됩니다."));
                }

                if (unit.characterStat.staminaRegenPerSecond < 5f)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Info, "characterStat.staminaRegenPerSecond", "REGEN_FLOOR_CLAMP",
                        $"staminaRegenPerSecond({unit.characterStat.staminaRegenPerSecond})는 런타임에 최소 5로 클램핑됩니다."));
                }
            }

            if (unit.minDropGoldAmount > unit.maxDropGoldAmount)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "minDropGoldAmount", "GOLD_RANGE_INVALID",
                    $"최소 드롭 골드({unit.minDropGoldAmount})가 최대 드롭 골드({unit.maxDropGoldAmount})보다 큽니다."));
            }

            // 3. 짝 AI Lua 스크립트 존재 여부 (Warning)
            if (!string.IsNullOrEmpty(unit.unitId))
            {
                string luaPath = _repo.ResolveUnitLuaPath(record.ModId, unit.unitId, out bool luaExists);
                if (!luaExists)
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, "luaScript", "LUA_MISSING",
                        $"대응 AI Lua 스크립트가 없습니다: Scripts/NPCs|Enemies/{Path.GetFileName(luaPath)}"));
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

        public List<ValidationIssue> ValidateDialogue(ModRecord<DialogueData> record)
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
                        _repo.ResolveChoiceLuaPath(record.ModId, normalizedLuaName, out bool luaExists);
                        if (!luaExists)
                        {
                            issues.Add(new ValidationIssue(ValidationSeverity.Warning, choiceKey, "CHOICE_LUA_MISSING",
                                $"노드 '{node.nodeID}' 선택지[{c}]의 Choice Lua 스크립트 'Scripts/Choices/{normalizedLuaName}.lua'를 찾을 수 없습니다."));
                        }
                    }
                }
            }

            // 5. 도달 불가 고립 노드 검사 (startNodeID + ExternalEntryNodeIds에서 BFS, 순환 방어)
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();

            if (!string.IsNullOrWhiteSpace(dialogue.startNodeID) && nodeMap.ContainsKey(dialogue.startNodeID))
            {
                reachable.Add(dialogue.startNodeID);
                queue.Enqueue(dialogue.startNodeID);
            }

            foreach (string extId in ExternalEntryNodeIds)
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
                    !ExternalEntryNodeIds.Contains(node.nodeID) &&
                    reportedOrphans.Add(node.nodeID))
                {
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, $"node:{node.nodeID}", "ORPHAN_NODE",
                        $"노드 '{node.nodeID}'은(는) startNodeID('{dialogue.startNodeID}')에서 도달할 수 없는 고립 노드입니다."));
                }
            }

            return issues;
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
