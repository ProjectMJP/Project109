using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Project109.ModContentEditor.Core.Workspace;

namespace Project109.ModContentEditor.Core.Validation
{
    /// <summary>
    /// ModContentEditor에서 인라인 편집 및 정적 린트를 지원하는 Lua 스크립트 종류입니다.
    /// </summary>
    public enum ModLuaScriptKind
    {
        Card = 0,
        Unit = 1,
        Choice = 2,
        Predicate = 3
    }

    /// <summary>
    /// 단일 Lua 스크립트 정적 린트에 필요한 컨텍스트 정보입니다.
    /// </summary>
    public sealed class LuaLintContext
    {
        public ModLuaScriptKind Kind { get; set; }
        public string ModId { get; set; } = ModWorkspaceRepository.CoreModId;
        public string FieldKeyPrefix { get; set; } = "luaScript";
        public string ExpectedBaseName { get; set; } = string.Empty;
        public string ActualDiskBaseName { get; set; } = string.Empty;
        public bool IsCaseMismatch { get; set; }
        public DialogueData OwnerDialogue { get; set; }
    }

    /// <summary>
    /// PlayMode 실행 없이 Card/Unit/Choice/Predicate Lua 스크립트의
    /// ① XLua 샌드박스·ref 구조체 return 누락(Error),
    /// ② 콜백 함수명 계약·오타(Warning),
    /// ③ 파일명 대소문자 불일치(Warning),
    /// ④ Lua 내부 ID 문자열 리터럴 참조(Warning)
    /// 를 고속으로 검사하는 순수 C# 정적 린터입니다.
    /// </summary>
    public sealed class ModLuaStaticLinter
    {
        // =====================================================================
        // 1. 콜백 함수 계약 화이트리스트 (LuaManager / Card / NPCUnitController SSOT)
        // =====================================================================

        private static readonly HashSet<string> ChoiceContractCallbacks = new HashSet<string>(StringComparer.Ordinal)
        {
            "CanSelect", "GetDescription", "ExecuteChoice", "IsVisible", "ResetState", "ResetChoiceState"
        };

        private static readonly Dictionary<string, string> ChoiceTypoAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Execute", "ExecuteChoice" },
            { "OnExecute", "ExecuteChoice" },
            { "RunChoice", "ExecuteChoice" },
            { "GetDesc", "GetDescription" },
            { "Description", "GetDescription" },
            { "CanChoose", "CanSelect" },
            { "IsSelectable", "CanSelect" },
            { "Visible", "IsVisible" },
            { "ShowChoice", "IsVisible" },
            { "Reset", "ResetState" }
        };

        private static readonly HashSet<string> PredicateContractCallbacks = new HashSet<string>(StringComparer.Ordinal)
        {
            "Evaluate", "CanRoute"
        };

        private static readonly Dictionary<string, string> PredicateTypoAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Eval", "Evaluate" },
            { "Check", "Evaluate" },
            { "Test", "Evaluate" },
            { "Condition", "Evaluate" },
            { "CanTrigger", "CanRoute" },
            { "ShouldRoute", "CanRoute" }
        };

        private static readonly HashSet<string> CharacterEventCallbacks = new HashSet<string>(StringComparer.Ordinal)
        {
            "OnBeforeDealDamage", "OnBeforeTakeDamage", "OnAfterDealDamage", "OnAfterTakeDamage",
            "OnBreakShield", "OnShieldBroken", "OnKill", "OnAfterCollision",
            "OnBeforeGiveHeal", "OnBeforeTakeHeal", "OnAfterGiveHeal", "OnAfterTakeHeal",
            "OnBeforeGiveShield", "OnBeforeTakeShield", "OnAfterGiveShield", "OnAfterTakeShield",
            "OnBeforeSpendStamina", "OnAfterSpendStamina", "OnBeforeTakeStamina", "OnAfterTakeStamina",
            "OnBeforeGiveStamina", "OnAfterGiveStamina", "OnCalculateTurnEndStamina",
            "OnBeforeMove", "OnAfterMove", "OnBeforeForcedMove", "OnAfterForcedMove",
            "OnBattleStart", "OnBattleEnd", "OnTurnStart", "OnTurnEnd", "OnDeath",
            "OnBeforeUseCard", "OnAfterUseCard", "OnTryUseCard", "OnDiscardCard",
            "OnDrawCard", "OnExhaustCard", "OnShuffleDeck", "OnEraseCard",
            "OnBeforeGiveEffect", "OnBeforeTakeEffect", "OnAfterGiveEffect", "OnAfterTakeEffect",
            "OnBeforeRemoveEffect", "OnAfterRemoveEffect"
        };

        private static readonly HashSet<string> PlayerEventCallbacks = new HashSet<string>(StringComparer.Ordinal)
        {
            "OnAddRelic", "OnRemoveRelic",
            "OnAddCard", "OnRemoveCard", "OnCardUpgrade", "OnCardsRefreshed",
            "OnAddGold", "OnRemoveGold", "OnAddMemorySharp", "OnRemoveMemorySharp"
        };

        private static readonly HashSet<string> CardContractCallbacks = BuildCardContractCallbacks();

        private static readonly Dictionary<string, string> CardTypoAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Excute", "Execute" },
            { "ExecuteCard", "Execute" },
            { "GetDesc", "GetDescription" },
            { "CanUse", "CanPlay" },
            { "SpendCost", "SpendCosts" },
            { "OnRemove", "OnRemoved" },
            { "OnEndTurnInHand", "OnTurnEndInHand" }
        };

        private static readonly HashSet<string> UnitContractCallbacks = BuildUnitContractCallbacks();

        private static readonly Dictionary<string, string> UnitTypoAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ChooseCards", "ChooseCard" },
            { "SelectCard", "ChooseCard" },
            { "Eval", "Evaluate" },
            { "OnPhaseChanged", "OnPhaseChange" },
            { "PhaseChange", "OnPhaseChange" }
        };

        // =====================================================================
        // 2. 정규식 (컴파일 캐시)
        // =====================================================================

        private static readonly Regex QuotedStringStripRegex =
            new Regex("\"([^\"\\\\]|\\\\.)*\"|'([^'\\\\]|\\\\.)*'", RegexOptions.Compiled);

        private static readonly Regex SandboxForbiddenGlobalRegex =
            new Regex(@"\b(CS|io|os|debug|package)\.", RegexOptions.Compiled);

        private static readonly Regex SandboxForbiddenFuncRegex =
            new Regex(@"(?<![\.:])\b(dofile|loadfile|load)\s*\(", RegexOptions.Compiled);

        private static readonly Regex MissingUnityPrefixRegex =
            new Regex(@"(?<!\.)\b(Vector2Int|Vector3|Vector2|Quaternion|Color)\s*\(", RegexOptions.Compiled);

        private static readonly Regex RefEventDeclRegex = new Regex(
            @"\bfunction\s+[\w\.]+\s*[:\.]\s*(OnBeforeDealDamage|OnBeforeTakeDamage|OnBeforeGiveHeal|OnBeforeTakeHeal|OnBeforeGiveShield|OnBeforeTakeShield|OnBeforeSpendStamina|OnBeforeTakeStamina|OnBeforeGiveStamina|OnCalculateTurnEndStamina|OnBeforeMove|OnBeforeForcedMove|OnBeforeGiveEffect|OnBeforeTakeEffect)\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex BareReturnRegex =
            new Regex(@"\breturn\s*(?:$|;|end\b)", RegexOptions.Compiled);

        private static readonly Regex ValueReturnRegex =
            new Regex(@"\breturn\s+(?!end\b|;|--)\S", RegexOptions.Compiled);

        private static readonly Regex BlockOpenKeywordRegex =
            new Regex(@"\b(function|do|repeat)\b", RegexOptions.Compiled);

        private static readonly Regex ThenKeywordRegex = new Regex(@"\bthen\b", RegexOptions.Compiled);
        private static readonly Regex ElseIfKeywordRegex = new Regex(@"\belseif\b", RegexOptions.Compiled);
        private static readonly Regex BlockCloseKeywordRegex = new Regex(@"\b(end|until)\b", RegexOptions.Compiled);
        private static readonly Regex EndKeywordRegex = new Regex(@"\bend\b", RegexOptions.Compiled);
        private static readonly Regex IfKeywordRegex = new Regex(@"\bif\b", RegexOptions.Compiled);

        private static readonly Regex GlobalFunctionDeclRegex =
            new Regex(@"^\s*function\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled);

        private static readonly Regex MethodFunctionDeclRegex =
            new Regex(@"\bfunction\s+([A-Za-z_][A-Za-z0-9_]*)\s*[:\.]\s*([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled);

        // Choice/Predicate API 문자열 리터럴 호출
        private static readonly Regex ChoiceDmCallRegex = new Regex(
            @"\bdm\s*:\s*(AddCard|HasRelic|RemoveRelicByName|OverrideNextNode|StartBattle|GetFlag|SetFlag|GetFlagInt|SetFlagInt|AddFlagInt|HasSeenDialogue|MarkDialogueSeen)\s*\(\s*(?:""([^""\\]*)""|'([^'\\]*)')",
            RegexOptions.Compiled);

        private static readonly Regex PredicateCtxCallRegex = new Regex(
            @"\b[A-Za-z_][A-Za-z0-9_]*\s*:\s*(GetFlag|GetFlagInt|HasSeenDialogue)\s*\(\s*(?:""([^""\\]*)""|'([^'\\]*)')",
            RegexOptions.Compiled);

        private static readonly Regex QueryConditionCallRegex = new Regex(
            @":\s*QueryCondition\s*\(\s*(?:""([^""\\]*)""|'([^'\\]*)')(?:\s*,\s*(?:""([^""\\]*)""|'([^'\\]*)'))?",
            RegexOptions.Compiled);

        // Card/Unit 이펙트 및 적 카드 ID 리터럴 호출
        private static readonly Regex TwoArgEffectCallRegex = new Regex(
            @":\s*(?:TakeEffect|GiveEffect)\s*\([^,\r\n]+,\s*(?:""([^""\\]*)""|'([^'\\]*)')",
            RegexOptions.Compiled);

        private static readonly Regex SingleArgEffectCallRegex = new Regex(
            @":\s*(?:GetEffectStack|HasEffect|RemoveEffect)\s*\(\s*(?:""([^""\\]*)""|'([^'\\]*)')",
            RegexOptions.Compiled);

        private static readonly Regex UnitCardIdFieldRegex = new Regex(
            @"\bcardId\s*=\s*(?:""([^""\\]*)""|'([^'\\]*)')",
            RegexOptions.Compiled);

        private static readonly Regex ReturnStringLiteralRegex = new Regex(
            @"\breturn\s+(?:""([^""\\]*)""|'([^'\\]*)')",
            RegexOptions.Compiled);

        private readonly ModWorkspaceRepository _repo;

        public ModLuaStaticLinter(ModWorkspaceRepository repo)
        {
            _repo = repo;
        }

        /// <summary>
        /// Lua 소스 문자열을 정적 린트하여 ValidationIssue 목록을 반환합니다.
        /// </summary>
        public List<ValidationIssue> Lint(string sourceCode, LuaLintContext context)
        {
            var issues = new List<ValidationIssue>();
            context ??= new LuaLintContext();
            string fieldPrefix = string.IsNullOrWhiteSpace(context.FieldKeyPrefix) ? "luaScript" : context.FieldKeyPrefix;

            // 1. 파일명 대소문자 불일치 검사 (Warning)
            if (context.IsCaseMismatch &&
                !string.IsNullOrEmpty(context.ExpectedBaseName) &&
                !string.IsNullOrEmpty(context.ActualDiskBaseName))
            {
                issues.Add(new ValidationIssue(
                    ValidationSeverity.Warning,
                    fieldPrefix,
                    "LUA_FILENAME_CASE_MISMATCH",
                    $"Lua 참조명('{context.ExpectedBaseName}')과 실제 디스크 파일명('{context.ActualDiskBaseName}.lua')의 대소문자가 다릅니다. (OS 간 호환성을 위해 일치시키세요)"));
            }

            if (string.IsNullOrWhiteSpace(sourceCode))
            {
                return issues;
            }

            string commentStripped = StripCommentsPreserveLines(sourceCode);
            string[] lines = commentStripped.Replace("\r\n", "\n").Split('\n');
            string[] sandboxLines = MaskLongBracketStringsPreserveLines(commentStripped).Replace("\r\n", "\n").Split('\n');

            // 2. XLua 샌드박스 & ref 구조체 이벤트 return 검사 (Error)
            LintSandboxAndRefReturns(sandboxLines, fieldPrefix, issues);

            // 3. 콜백 함수명 계약 및 오타 검사 (Warning)
            LintCallbackContracts(lines, context.Kind, fieldPrefix, issues);

            // 4. Lua 내부 ID 문자열 리터럴 참조 검사 (Warning)
            LintIdLiteralReferences(lines, context, fieldPrefix, issues);

            return issues;
        }

        private static string FormatLineFieldKey(string fieldPrefix, int lineNumber)
        {
            return $"{fieldPrefix}:L{lineNumber}";
        }

        private static void LintSandboxAndRefReturns(string[] lines, string fieldPrefix, List<ValidationIssue> issues)
        {
            bool inRefHandler = false;
            string refHandlerName = string.Empty;
            int refHandlerStartLine = 0;
            int refBlockDepth = 0;
            bool hasTopLevelValueReturn = false;

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNumber = i + 1;
                string codePart = lines[i];
                if (string.IsNullOrWhiteSpace(codePart)) continue;

                // 문자열 리터럴 내부 텍스트는 오탐 방지를 위해 빈 문자열로 마스킹
                string sanitized = QuotedStringStripRegex.Replace(codePart, "\"\"");

                Match forbiddenGlobal = SandboxForbiddenGlobalRegex.Match(sanitized);
                if (forbiddenGlobal.Success)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        FormatLineFieldKey(fieldPrefix, lineNumber),
                        "LUA_SANDBOX_FORBIDDEN",
                        $"L{lineNumber}: XLua 샌드박스 금지 전역 '{forbiddenGlobal.Groups[1].Value}.*' 사용이 감지되었습니다.",
                        lineNumber));
                }

                Match forbiddenFunc = SandboxForbiddenFuncRegex.Match(sanitized);
                if (forbiddenFunc.Success)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        FormatLineFieldKey(fieldPrefix, lineNumber),
                        "LUA_SANDBOX_FORBIDDEN",
                        $"L{lineNumber}: XLua 샌드박스 금지 함수 '{forbiddenFunc.Groups[1].Value}()' 호출이 감지되었습니다.",
                        lineNumber));
                }

                Match missingPrefix = MissingUnityPrefixRegex.Match(sanitized);
                if (missingPrefix.Success)
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Error,
                        FormatLineFieldKey(fieldPrefix, lineNumber),
                        "LUA_UNITY_PREFIX_MISSING",
                        $"L{lineNumber}: XLua 샌드박스 내 'UnityEngine.' 접두사가 누락되었습니다 ('{missingPrefix.Groups[1].Value}(...)' → 'UnityEngine.{missingPrefix.Groups[1].Value}(...)').",
                        lineNumber));
                }

                // ref 구조체 이벤트 14종 return 누락 및 bare return 검사 (audit-project.ps1 V-08 동일 로직)
                if (!inRefHandler)
                {
                    Match refMatch = RefEventDeclRegex.Match(sanitized);
                    if (refMatch.Success)
                    {
                        inRefHandler = true;
                        refHandlerName = refMatch.Groups[1].Value;
                        refHandlerStartLine = lineNumber;
                        refBlockDepth = 1;
                        hasTopLevelValueReturn = false;

                        if (BareReturnRegex.IsMatch(sanitized))
                        {
                            issues.Add(new ValidationIssue(
                                ValidationSeverity.Error,
                                FormatLineFieldKey(fieldPrefix, lineNumber),
                                "LUA_REF_EVENT_BARE_RETURN",
                                $"L{lineNumber}: ref 구조체 이벤트 '{refHandlerName}' 내부에 값 없는 bare return이 감지되었습니다. 반드시 'return info'를 반환하세요.",
                                lineNumber));
                        }

                        if (ValueReturnRegex.IsMatch(sanitized))
                        {
                            hasTopLevelValueReturn = true;
                        }

                        int endCount = EndKeywordRegex.Matches(sanitized).Count;
                        refBlockDepth -= endCount;
                        if (refBlockDepth <= 0)
                        {
                            if (!hasTopLevelValueReturn)
                            {
                                issues.Add(new ValidationIssue(
                                    ValidationSeverity.Error,
                                    FormatLineFieldKey(fieldPrefix, refHandlerStartLine),
                                    "LUA_REF_EVENT_RETURN_MISSING",
                                    $"L{refHandlerStartLine}: ref 구조체 이벤트 '{refHandlerName}'에 'return info'가 누락되었습니다 (C# ref 구조체 default 초기화 위험).",
                                    refHandlerStartLine));
                            }
                            inRefHandler = false;
                        }
                    }
                }
                else
                {
                    int depthBeforeLine = refBlockDepth;
                    if (BareReturnRegex.IsMatch(sanitized))
                    {
                        issues.Add(new ValidationIssue(
                            ValidationSeverity.Error,
                            FormatLineFieldKey(fieldPrefix, lineNumber),
                            "LUA_REF_EVENT_BARE_RETURN",
                            $"L{lineNumber}: ref 구조체 이벤트 '{refHandlerName}' 내부에 값 없는 bare return이 감지되었습니다. 반드시 'return info'를 반환하세요.",
                            lineNumber));
                    }

                    if (depthBeforeLine == 1 && ValueReturnRegex.IsMatch(sanitized) && !IfKeywordRegex.IsMatch(sanitized))
                    {
                        hasTopLevelValueReturn = true;
                    }

                    int openCount = BlockOpenKeywordRegex.Matches(sanitized).Count;
                    int thenCount = ThenKeywordRegex.Matches(sanitized).Count;
                    int elseifCount = ElseIfKeywordRegex.Matches(sanitized).Count;
                    openCount += Math.Max(0, thenCount - elseifCount);
                    int closeCount = BlockCloseKeywordRegex.Matches(sanitized).Count;
                    refBlockDepth += (openCount - closeCount);

                    if (refBlockDepth <= 0)
                    {
                        if (!hasTopLevelValueReturn)
                        {
                            issues.Add(new ValidationIssue(
                                ValidationSeverity.Error,
                                FormatLineFieldKey(fieldPrefix, refHandlerStartLine),
                                "LUA_REF_EVENT_RETURN_MISSING",
                                $"L{refHandlerStartLine}: ref 구조체 이벤트 '{refHandlerName}' 최상위 경로에 'return info'가 누락되었습니다 (C# ref 구조체 default 초기화 위험).",
                                refHandlerStartLine));
                        }
                        inRefHandler = false;
                    }
                }
            }
        }

        private static void LintCallbackContracts(string[] lines, ModLuaScriptKind kind, string fieldPrefix, List<ValidationIssue> issues)
        {
            int validContractCount = 0;
            bool hasNonEmptyCode = false;

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNumber = i + 1;
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;
                hasNonEmptyCode = true;

                if (kind == ModLuaScriptKind.Choice || kind == ModLuaScriptKind.Predicate)
                {
                    Match gm = GlobalFunctionDeclRegex.Match(line);
                    if (!gm.Success) continue;

                    string fnName = gm.Groups[1].Value;
                    HashSet<string> contractSet = kind == ModLuaScriptKind.Choice ? ChoiceContractCallbacks : PredicateContractCallbacks;
                    Dictionary<string, string> aliasMap = kind == ModLuaScriptKind.Choice ? ChoiceTypoAliases : PredicateTypoAliases;

                    if (contractSet.Contains(fnName))
                    {
                        validContractCount++;
                    }
                    else if (TrySuggestContractName(fnName, contractSet, aliasMap, out string suggested))
                    {
                        issues.Add(new ValidationIssue(
                            ValidationSeverity.Warning,
                            FormatLineFieldKey(fieldPrefix, lineNumber),
                            "LUA_CALLBACK_TYPO",
                            $"L{lineNumber}: 전역 함수 '{fnName}'은(는) {kind} 계약 콜백 오타로 보입니다. '{suggested}'을(를) 의도하셨나요?",
                            lineNumber));
                    }
                }
                else
                {
                    Match mm = MethodFunctionDeclRegex.Match(line);
                    if (!mm.Success) continue;

                    string methodName = mm.Groups[2].Value;
                    HashSet<string> contractSet = kind == ModLuaScriptKind.Card ? CardContractCallbacks : UnitContractCallbacks;
                    Dictionary<string, string> aliasMap = kind == ModLuaScriptKind.Card ? CardTypoAliases : UnitTypoAliases;

                    if (contractSet.Contains(methodName))
                    {
                        if (kind == ModLuaScriptKind.Card)
                        {
                            if (methodName != "OnInit" && methodName != "GetDescription")
                            {
                                validContractCount++;
                            }
                        }
                        else
                        {
                            if (methodName == "Evaluate" || methodName == "ChooseCard")
                            {
                                validContractCount++;
                            }
                        }
                    }
                    else if (TrySuggestContractName(methodName, contractSet, aliasMap, out string suggested))
                    {
                        issues.Add(new ValidationIssue(
                            ValidationSeverity.Warning,
                            FormatLineFieldKey(fieldPrefix, lineNumber),
                            "LUA_CALLBACK_TYPO",
                            $"L{lineNumber}: 메서드 '{methodName}'은(는) {kind} 계약 콜백 오타로 보입니다. '{suggested}'을(를) 의도하셨나요?",
                            lineNumber));
                    }
                }
            }

            if (hasNonEmptyCode && validContractCount == 0)
            {
                string expectedDesc = kind switch
                {
                    ModLuaScriptKind.Choice => "CanSelect, GetDescription, ExecuteChoice, IsVisible, ResetState",
                    ModLuaScriptKind.Predicate => "Evaluate 또는 CanRoute",
                    ModLuaScriptKind.Card => "Execute (또는 OnTurnEndInHand / 이벤트 콜백)",
                    ModLuaScriptKind.Unit => "Evaluate 또는 ChooseCard",
                    _ => string.Empty
                };
                issues.Add(new ValidationIssue(
                    ValidationSeverity.Warning,
                    FormatLineFieldKey(fieldPrefix, 1),
                    "LUA_CALLBACK_MISSING_CONTRACT",
                    $"{kind} Lua에 핵심 계약 콜백({expectedDesc})이 정의되어 있지 않습니다.",
                    1));
            }
        }

        private void LintIdLiteralReferences(string[] lines, LuaLintContext context, string fieldPrefix, List<ValidationIssue> issues)
        {
            if (_repo == null) return;

            string modId = string.IsNullOrEmpty(context.ModId) ? ModWorkspaceRepository.CoreModId : context.ModId;
            HashSet<string> mergedCards = _repo.GetMergedCardIdsUpToMod(modId);
            HashSet<string> mergedRelics = _repo.GetMergedRelicIdsUpToMod(modId);
            HashSet<string> mergedBattles = _repo.GetMergedBattleIdsUpToMod(modId);
            HashSet<string> mergedEffects = _repo.GetMergedEffectIdsUpToMod(modId);
            Dictionary<string, DialogueData> mergedDialogues = _repo.GetMergedDialoguesUpToMod(modId);
            Dictionary<string, NarrativeFlagData> mergedFlags = _repo.GetMergedNarrativeFlagsUpToMod(modId);

            HashSet<string> ownerNodeIds = null;
            if (context.OwnerDialogue != null && context.OwnerDialogue.nodes != null)
            {
                ownerNodeIds = new HashSet<string>(StringComparer.Ordinal);
                for (int n = 0; n < context.OwnerDialogue.nodes.Count; n++)
                {
                    DialogueNode node = context.OwnerDialogue.nodes[n];
                    if (node != null && !string.IsNullOrWhiteSpace(node.nodeID))
                    {
                        ownerNodeIds.Add(node.nodeID);
                    }
                }
            }

            bool inChooseCardFn = false;
            int chooseCardDepth = 0;

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNumber = i + 1;
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                if (context.Kind == ModLuaScriptKind.Choice)
                {
                    foreach (Match m in ChoiceDmCallRegex.Matches(line))
                    {
                        string method = m.Groups[1].Value;
                        string arg = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                        if (string.IsNullOrWhiteSpace(arg)) continue;
                        string trimmedArg = arg.Trim();

                        switch (method)
                        {
                            case "AddCard":
                                if (mergedCards.Count > 0 && !mergedCards.Contains(trimmedArg))
                                {
                                    issues.Add(new ValidationIssue(
                                        ValidationSeverity.Warning,
                                        FormatLineFieldKey(fieldPrefix, lineNumber),
                                        "LUA_REF_CARD_MISSING",
                                        $"L{lineNumber}: dm:AddCard(\"{trimmedArg}\")의 카드 ID가 합산 Card DB에 존재하지 않습니다.",
                                        lineNumber));
                                }
                                break;

                            case "HasRelic":
                            case "RemoveRelicByName":
                                if (mergedRelics.Count > 0 && !mergedRelics.Contains(trimmedArg))
                                {
                                    issues.Add(new ValidationIssue(
                                        ValidationSeverity.Warning,
                                        FormatLineFieldKey(fieldPrefix, lineNumber),
                                        "LUA_REF_RELIC_MISSING",
                                        $"L{lineNumber}: dm:{method}(\"{trimmedArg}\")의 유물 ID가 합산 Relic DB에 존재하지 않습니다.",
                                        lineNumber));
                                }
                                break;

                            case "OverrideNextNode":
                                if (ownerNodeIds != null &&
                                    !string.Equals(trimmedArg, ModContentValidator.LegacyEndDialogueToken, StringComparison.Ordinal) &&
                                    !ownerNodeIds.Contains(trimmedArg))
                                {
                                    issues.Add(new ValidationIssue(
                                        ValidationSeverity.Warning,
                                        FormatLineFieldKey(fieldPrefix, lineNumber),
                                        "LUA_REF_NODE_MISSING",
                                        $"L{lineNumber}: dm:OverrideNextNode(\"{trimmedArg}\")의 대상 노드가 현재 대화('{context.OwnerDialogue.dialogueID}')에 존재하지 않습니다.",
                                        lineNumber));
                                }
                                break;

                            case "StartBattle":
                                if (mergedBattles.Count > 0 && !mergedBattles.Contains(trimmedArg))
                                {
                                    issues.Add(new ValidationIssue(
                                        ValidationSeverity.Warning,
                                        FormatLineFieldKey(fieldPrefix, lineNumber),
                                        "LUA_REF_BATTLE_MISSING",
                                        $"L{lineNumber}: dm:StartBattle(\"{trimmedArg}\")의 전투 ID가 합산 Battle DB에 존재하지 않습니다.",
                                        lineNumber));
                                }
                                break;

                            case "GetFlag":
                            case "SetFlag":
                            case "GetFlagInt":
                            case "SetFlagInt":
                            case "AddFlagInt":
                                if (!mergedFlags.ContainsKey(trimmedArg))
                                {
                                    issues.Add(new ValidationIssue(
                                        ValidationSeverity.Warning,
                                        FormatLineFieldKey(fieldPrefix, lineNumber),
                                        "LUA_REF_FLAG_MISSING",
                                        $"L{lineNumber}: dm:{method}(\"{trimmedArg}\")의 서사 플래그가 YAML/NarrativeFlags에 정의되어 있지 않습니다.",
                                        lineNumber));
                                }
                                break;

                            case "HasSeenDialogue":
                            case "MarkDialogueSeen":
                                if (mergedDialogues.Count > 0 && !mergedDialogues.ContainsKey(trimmedArg))
                                {
                                    issues.Add(new ValidationIssue(
                                        ValidationSeverity.Warning,
                                        FormatLineFieldKey(fieldPrefix, lineNumber),
                                        "LUA_REF_DIALOGUE_MISSING",
                                        $"L{lineNumber}: dm:{method}(\"{trimmedArg}\")의 대화 ID가 합산 Dialogue DB에 존재하지 않습니다.",
                                        lineNumber));
                                }
                                break;
                        }
                    }

                    LintQueryConditionCalls(line, lineNumber, fieldPrefix, mergedRelics, mergedCards, issues);
                }
                else if (context.Kind == ModLuaScriptKind.Predicate)
                {
                    foreach (Match m in PredicateCtxCallRegex.Matches(line))
                    {
                        string method = m.Groups[1].Value;
                        string arg = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                        if (string.IsNullOrWhiteSpace(arg)) continue;
                        string trimmedArg = arg.Trim();

                        if (method == "GetFlag" || method == "GetFlagInt")
                        {
                            if (!mergedFlags.ContainsKey(trimmedArg))
                            {
                                issues.Add(new ValidationIssue(
                                    ValidationSeverity.Warning,
                                    FormatLineFieldKey(fieldPrefix, lineNumber),
                                    "LUA_REF_FLAG_MISSING",
                                    $"L{lineNumber}: {method}(\"{trimmedArg}\")의 서사 플래그가 YAML/NarrativeFlags에 정의되어 있지 않습니다.",
                                    lineNumber));
                            }
                        }
                        else if (method == "HasSeenDialogue")
                        {
                            if (mergedDialogues.Count > 0 && !mergedDialogues.ContainsKey(trimmedArg))
                            {
                                issues.Add(new ValidationIssue(
                                    ValidationSeverity.Warning,
                                    FormatLineFieldKey(fieldPrefix, lineNumber),
                                    "LUA_REF_DIALOGUE_MISSING",
                                    $"L{lineNumber}: HasSeenDialogue(\"{trimmedArg}\")의 대화 ID가 합산 Dialogue DB에 존재하지 않습니다.",
                                    lineNumber));
                            }
                        }
                    }

                    LintQueryConditionCalls(line, lineNumber, fieldPrefix, mergedRelics, mergedCards, issues);
                }
                else
                {
                    // Card / Unit 공용 이펙트 ID 리터럴 참조 검사
                    if (mergedEffects.Count > 0)
                    {
                        foreach (Match m in TwoArgEffectCallRegex.Matches(line))
                        {
                            string effectId = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                            if (!string.IsNullOrWhiteSpace(effectId) && !mergedEffects.Contains(effectId.Trim()))
                            {
                                issues.Add(new ValidationIssue(
                                    ValidationSeverity.Warning,
                                    FormatLineFieldKey(fieldPrefix, lineNumber),
                                    "LUA_REF_EFFECT_MISSING",
                                    $"L{lineNumber}: 이펙트 ID '{effectId}'가 합산 Effect DB에 존재하지 않습니다.",
                                    lineNumber));
                            }
                        }

                        foreach (Match m in SingleArgEffectCallRegex.Matches(line))
                        {
                            string effectId = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                            if (!string.IsNullOrWhiteSpace(effectId) && !mergedEffects.Contains(effectId.Trim()))
                            {
                                issues.Add(new ValidationIssue(
                                    ValidationSeverity.Warning,
                                    FormatLineFieldKey(fieldPrefix, lineNumber),
                                    "LUA_REF_EFFECT_MISSING",
                                    $"L{lineNumber}: 이펙트 ID '{effectId}'가 합산 Effect DB에 존재하지 않습니다.",
                                    lineNumber));
                            }
                        }
                    }

                    // Unit AI Lua 전용: ChooseCard 반환값 및 cardId = "..." 리터럴 카드 ID 검증
                    if (context.Kind == ModLuaScriptKind.Unit && mergedCards.Count > 0)
                    {
                        foreach (Match m in UnitCardIdFieldRegex.Matches(line))
                        {
                            string cardId = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                            if (!string.IsNullOrWhiteSpace(cardId) && !mergedCards.Contains(cardId.Trim()))
                            {
                                issues.Add(new ValidationIssue(
                                    ValidationSeverity.Warning,
                                    FormatLineFieldKey(fieldPrefix, lineNumber),
                                    "LUA_REF_CARD_MISSING",
                                    $"L{lineNumber}: cardId = \"{cardId}\"의 카드 ID가 합산 Card DB에 존재하지 않습니다.",
                                    lineNumber));
                            }
                        }

                        string sanitized = QuotedStringStripRegex.Replace(line, "\"\"");
                        if (!inChooseCardFn)
                        {
                            Match mm = MethodFunctionDeclRegex.Match(sanitized);
                            if (mm.Success && string.Equals(mm.Groups[2].Value, "ChooseCard", StringComparison.Ordinal))
                            {
                                inChooseCardFn = true;
                                chooseCardDepth = 1 - EndKeywordRegex.Matches(sanitized).Count;
                                CheckUnitChooseCardReturn(line, lineNumber, fieldPrefix, mergedCards, issues);
                                if (chooseCardDepth <= 0) inChooseCardFn = false;
                            }
                        }
                        else
                        {
                            CheckUnitChooseCardReturn(line, lineNumber, fieldPrefix, mergedCards, issues);
                            int openCount = BlockOpenKeywordRegex.Matches(sanitized).Count;
                            int thenCount = ThenKeywordRegex.Matches(sanitized).Count;
                            int elseifCount = ElseIfKeywordRegex.Matches(sanitized).Count;
                            openCount += Math.Max(0, thenCount - elseifCount);
                            int closeCount = BlockCloseKeywordRegex.Matches(sanitized).Count;
                            chooseCardDepth += (openCount - closeCount);
                            if (chooseCardDepth <= 0) inChooseCardFn = false;
                        }
                    }
                }
            }
        }

        private static void CheckUnitChooseCardReturn(
            string line,
            int lineNumber,
            string fieldPrefix,
            HashSet<string> mergedCards,
            List<ValidationIssue> issues)
        {
            foreach (Match m in ReturnStringLiteralRegex.Matches(line))
            {
                string cardId = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                if (!string.IsNullOrWhiteSpace(cardId) && !mergedCards.Contains(cardId.Trim()))
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Warning,
                        FormatLineFieldKey(fieldPrefix, lineNumber),
                        "LUA_REF_CARD_MISSING",
                        $"L{lineNumber}: ChooseCard 반환 카드 ID '{cardId}'가 합산 Card DB에 존재하지 않습니다.",
                        lineNumber));
                }
            }
        }

        private static void LintQueryConditionCalls(
            string line,
            int lineNumber,
            string fieldPrefix,
            HashSet<string> mergedRelics,
            HashSet<string> mergedCards,
            List<ValidationIssue> issues)
        {
            foreach (Match m in QueryConditionCallRegex.Matches(line))
            {
                string queryKey = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                string targetId = m.Groups[3].Success ? m.Groups[3].Value : (m.Groups[4].Success ? m.Groups[4].Value : string.Empty);

                if (string.IsNullOrWhiteSpace(queryKey)) continue;
                string trimmedKey = queryKey.Trim();
                if (!NarrativeConditionRegistry.TryGetDefinition(trimmedKey, out NarrativeConditionDefinition def))
                {
                    issues.Add(new ValidationIssue(
                        ValidationSeverity.Warning,
                        FormatLineFieldKey(fieldPrefix, lineNumber),
                        "LUA_REF_QUERY_UNKNOWN",
                        $"L{lineNumber}: QueryCondition(\"{trimmedKey}\")은(는) 미등록 동적 조건 키입니다.",
                        lineNumber));
                    continue;
                }

                if (def.RequiresTargetId && !string.IsNullOrWhiteSpace(targetId))
                {
                    string trimmedTarget = targetId.Trim();
                    if (def.TargetKind == NarrativeConditionTargetKind.RelicId &&
                        mergedRelics.Count > 0 && !mergedRelics.Contains(trimmedTarget))
                    {
                        issues.Add(new ValidationIssue(
                            ValidationSeverity.Warning,
                            FormatLineFieldKey(fieldPrefix, lineNumber),
                            "LUA_REF_RELIC_MISSING",
                            $"L{lineNumber}: QueryCondition(\"{trimmedKey}\", \"{trimmedTarget}\")의 유물 ID가 합산 Relic DB에 존재하지 않습니다.",
                            lineNumber));
                    }
                    else if (def.TargetKind == NarrativeConditionTargetKind.CardId &&
                             mergedCards.Count > 0 && !mergedCards.Contains(trimmedTarget))
                    {
                        issues.Add(new ValidationIssue(
                            ValidationSeverity.Warning,
                            FormatLineFieldKey(fieldPrefix, lineNumber),
                            "LUA_REF_CARD_MISSING",
                            $"L{lineNumber}: QueryCondition(\"{trimmedKey}\", \"{trimmedTarget}\")의 카드 ID가 합산 Card DB에 존재하지 않습니다.",
                            lineNumber));
                    }
                }
            }
        }

        /// <summary>
        /// Lua 주석(-- 한 줄 및 --[=[...]=] 블록 주석)을 공백으로 치환하되 개행 문자를 보존하여
        /// 원본 라인 번호(1-based)가 100% 유지되도록 전처리합니다.
        /// </summary>
        public static string StripCommentsPreserveLines(string source)
        {
            if (string.IsNullOrEmpty(source)) return string.Empty;

            int len = source.Length;
            var sb = new StringBuilder(len);
            int i = 0;

            while (i < len)
            {
                char c = source[i];

                // 1. 문자열 리터럴 ("..." 또는 '...') 내부는 주석으로 해석하지 않음
                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    sb.Append(c);
                    i++;
                    while (i < len)
                    {
                        char sc = source[i];
                        sb.Append(sc);
                        i++;
                        if (sc == '\\' && i < len)
                        {
                            sb.Append(source[i]);
                            i++;
                        }
                        else if (sc == quote || sc == '\n')
                        {
                            break;
                        }
                    }
                    continue;
                }

                // 2. 긴 대괄호 문자열 [=[ ... ]=]
                if (c == '[' && TryMatchLongBracketOpen(source, i, out int strEqCount, out int strOpenLen))
                {
                    sb.Append(source, i, strOpenLen);
                    i += strOpenLen;
                    while (i < len)
                    {
                        if (source[i] == ']' && TryMatchLongBracketClose(source, i, strEqCount, out int closeLen))
                        {
                            sb.Append(source, i, closeLen);
                            i += closeLen;
                            break;
                        }
                        sb.Append(source[i]);
                        i++;
                    }
                    continue;
                }

                // 3. 주석 (-- 또는 --[=[...]=])
                if (c == '-' && i + 1 < len && source[i + 1] == '-')
                {
                    i += 2;
                    if (i < len && source[i] == '[' && TryMatchLongBracketOpen(source, i, out int cmtEqCount, out int cmtOpenLen))
                    {
                        i += cmtOpenLen;
                        while (i < len)
                        {
                            if (source[i] == ']' && TryMatchLongBracketClose(source, i, cmtEqCount, out int closeLen))
                            {
                                i += closeLen;
                                break;
                            }
                            if (source[i] == '\n') sb.Append('\n');
                            i++;
                        }
                    }
                    else
                    {
                        while (i < len && source[i] != '\n')
                        {
                            i++;
                        }
                    }
                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }

        /// <summary>
        /// 긴 대괄호 문자열([[...]], [=[...]=])의 내부 텍스트를 개행만 보존한 공백으로 마스킹하여
        /// 샌드박스/ref 검사 시 문자열 내부 키워드 오탐을 방지합니다.
        /// </summary>
        public static string MaskLongBracketStringsPreserveLines(string source)
        {
            if (string.IsNullOrEmpty(source)) return string.Empty;

            int len = source.Length;
            var sb = new StringBuilder(len);
            int i = 0;

            while (i < len)
            {
                char c = source[i];

                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    sb.Append(c);
                    i++;
                    while (i < len)
                    {
                        char sc = source[i];
                        sb.Append(sc);
                        i++;
                        if (sc == '\\' && i < len)
                        {
                            sb.Append(source[i]);
                            i++;
                        }
                        else if (sc == quote || sc == '\n')
                        {
                            break;
                        }
                    }
                    continue;
                }

                if (c == '[' && TryMatchLongBracketOpen(source, i, out int strEqCount, out int strOpenLen))
                {
                    sb.Append("\"\"");
                    i += strOpenLen;
                    while (i < len)
                    {
                        if (source[i] == ']' && TryMatchLongBracketClose(source, i, strEqCount, out int closeLen))
                        {
                            i += closeLen;
                            break;
                        }
                        if (source[i] == '\n') sb.Append('\n');
                        i++;
                    }
                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }

        private static bool TryMatchLongBracketOpen(string s, int index, out int eqCount, out int totalLen)
        {
            eqCount = 0;
            totalLen = 0;
            if (index >= s.Length || s[index] != '[') return false;

            int p = index + 1;
            while (p < s.Length && s[p] == '=')
            {
                eqCount++;
                p++;
            }
            if (p < s.Length && s[p] == '[')
            {
                totalLen = p - index + 1;
                return true;
            }
            return false;
        }

        private static bool TryMatchLongBracketClose(string s, int index, int expectedEqCount, out int totalLen)
        {
            totalLen = 0;
            if (index >= s.Length || s[index] != ']') return false;

            int p = index + 1;
            int eq = 0;
            while (p < s.Length && s[p] == '=')
            {
                eq++;
                p++;
            }
            if (eq == expectedEqCount && p < s.Length && s[p] == ']')
            {
                totalLen = p - index + 1;
                return true;
            }
            return false;
        }

        private static bool TrySuggestContractName(
            string candidate,
            HashSet<string> validNames,
            Dictionary<string, string> typoAliases,
            out string suggested)
        {
            suggested = null;
            if (string.IsNullOrWhiteSpace(candidate)) return false;

            if (typoAliases != null && typoAliases.TryGetValue(candidate, out string aliased))
            {
                suggested = aliased;
                return true;
            }

            // 1. 대소문자만 다른 경우 최우선 제안
            foreach (string valid in validNames)
            {
                if (string.Equals(candidate, valid, StringComparison.OrdinalIgnoreCase))
                {
                    suggested = valid;
                    return true;
                }
            }

            // 2. 편집 거리(Levenshtein) <= 2 (길이 4 이상 이름에 한정해 짧은 헬퍼 오탐 방지)
            if (candidate.Length < 4) return false;

            int bestDist = int.MaxValue;
            string bestName = null;
            string lowerCand = candidate.ToLowerInvariant();

            foreach (string valid in validNames)
            {
                if (Math.Abs(valid.Length - candidate.Length) > 2) continue;
                int dist = ComputeLevenshteinDistance(lowerCand, valid.ToLowerInvariant());
                int maxAllowed = valid.Length <= 6 ? 1 : 2;
                if (dist <= maxAllowed && dist < bestDist)
                {
                    bestDist = dist;
                    bestName = valid;
                }
            }

            if (bestName != null)
            {
                suggested = bestName;
                return true;
            }

            return false;
        }

        private static int ComputeLevenshteinDistance(string a, string b)
        {
            int n = a.Length;
            int m = b.Length;
            var prev = new int[m + 1];
            var curr = new int[m + 1];

            for (int j = 0; j <= m; j++) prev[j] = j;

            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;
                    int best = del < ins ? del : ins;
                    curr[j] = best < sub ? best : sub;
                }

                int[] tmp = prev;
                prev = curr;
                curr = tmp;
            }

            return prev[m];
        }

        private static HashSet<string> BuildCardContractCallbacks()
        {
            var set = new HashSet<string>(StringComparer.Ordinal)
            {
                "OnInit", "GetDescription", "Execute", "CanPlay", "SpendCosts", "OnRemoved", "OnTurnEndInHand"
            };
            foreach (string ev in CharacterEventCallbacks) set.Add(ev);
            foreach (string ev in PlayerEventCallbacks) set.Add(ev);
            return set;
        }

        private static HashSet<string> BuildUnitContractCallbacks()
        {
            var set = new HashSet<string>(StringComparer.Ordinal)
            {
                "OnInit", "ChooseCard", "Evaluate", "OnPhaseChange"
            };
            foreach (string ev in CharacterEventCallbacks) set.Add(ev);
            return set;
        }
    }
}
