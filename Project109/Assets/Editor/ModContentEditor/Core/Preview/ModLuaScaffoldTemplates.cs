using System.Text;

namespace Project109.ModContentEditor.Core.Preview
{
    /// <summary>
    /// 정적 감사(audit-project.ps1) XLua 샌드박스 규칙을 100% 준수하는
    /// 카드 및 유닛 AI 최소 Lua 스캐폴드 템플릿 생성기입니다.
    /// </summary>
    public static class ModLuaScaffoldTemplates
    {
        public static string BuildCardLuaTemplate(CardData card)
        {
            var sb = new StringBuilder();
            bool hasDamage = card != null && card.baseValues != null && card.baseValues.ContainsKey("damage");
            bool hasShield = card != null && card.baseValues != null && card.baseValues.ContainsKey("shield");
            bool hasHeal = card != null && card.baseValues != null && card.baseValues.ContainsKey("heal");

            sb.AppendLine("local card = {}");
            sb.AppendLine();
            sb.AppendLine("function card:OnInit(cardBase, owner)");
            sb.AppendLine("    self.base = cardBase");
            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("function card:GetDescription(cardBase, template)");
            sb.AppendLine("    local text = template or \"\"");
            if (card != null && card.baseValues != null)
            {
                foreach (string key in card.baseValues.Keys)
                {
                    if (string.IsNullOrEmpty(key)) continue;
                    sb.AppendLine($"    text = text:gsub(\"{{{key}}}\", tostring(cardBase:GetFormattedValue(\"{key}\")))");
                }
            }
            sb.AppendLine("    return text");
            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("function card:Execute(cardInfo)");
            sb.AppendLine("    local caster = cardInfo.caster");
            sb.AppendLine("    if caster == nil or caster.isDead then return end");

            if (hasShield)
            {
                sb.AppendLine("    local shield = self.base:GetEffectiveValue(\"shield\")");
                sb.AppendLine("    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))");
            }

            if (hasHeal)
            {
                sb.AppendLine("    local heal = self.base:GetEffectiveValue(\"heal\")");
                sb.AppendLine("    caster:TakeHeal(EventStructs.HealInfo(caster, caster, heal, 1))");
            }

            if (hasDamage)
            {
                sb.AppendLine("    local dmg = self.base:GetEffectiveValue(\"damage\")");
                sb.AppendLine("    local targets = cardInfo.targets");
                sb.AppendLine("    if targets ~= nil then");
                sb.AppendLine("        for i = 0, targets.Count - 1 do");
                sb.AppendLine("            local target = targets[i]");
                sb.AppendLine("            if target ~= nil and not target.isDead then");
                sb.AppendLine("                target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, 1))");
                sb.AppendLine("            end");
                sb.AppendLine("        end");
                sb.AppendLine("    end");
            }
            else if (!hasShield && !hasHeal)
            {
                sb.AppendLine("    -- TODO: 카드 효과 로직을 작성하세요.");
            }

            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("return card");
            return sb.ToString().Replace("\r\n", "\n");
        }

        public static string BuildUnitLuaTemplate(NPCUnitData unit, string defaultCardId = null)
        {
            var sb = new StringBuilder();
            string escapedCardId = string.IsNullOrEmpty(defaultCardId)
                ? string.Empty
                : defaultCardId.Replace("\\", "\\\\").Replace("\"", "\\\"");

            sb.AppendLine("local enemy = {}");
            sb.AppendLine();
            sb.AppendLine("function enemy:OnInit(character, controller)");
            sb.AppendLine("    self.character = character");
            sb.AppendLine("    self.controller = controller");
            sb.AppendLine("    self.turnCount = 0");
            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("function enemy:ChooseCard(character)");
            sb.AppendLine("    self.turnCount = (self.turnCount or 0) + 1");
            if (!string.IsNullOrEmpty(escapedCardId))
            {
                sb.AppendLine($"    return \"{escapedCardId}\"");
            }
            else
            {
                sb.AppendLine("    -- TODO: 사용할 적 카드 ID(예: \"적_검격\")를 반환하세요.");
                sb.AppendLine("    return nil");
            }
            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("function enemy:Evaluate(character)");
            sb.AppendLine("    return { cardId = self:ChooseCard(character) }");
            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("return enemy");
            return sb.ToString().Replace("\r\n", "\n");
        }

        public static string BuildChoiceLuaTemplate(string scriptName = null)
        {
            string title = string.IsNullOrWhiteSpace(scriptName) ? "NewChoice" : scriptName.Trim();
            var sb = new StringBuilder();
            sb.AppendLine($"-- {title}.lua");
            sb.AppendLine("-- 다이얼로그 선택지 Lua 스크립트");
            sb.AppendLine();
            sb.AppendLine("function CanSelect(dm)");
            sb.AppendLine("    return true");
            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("function ExecuteChoice(dm)");
            sb.AppendLine("    -- TODO: 선택지 실행 로직을 작성하세요. (예: dm:AddGold(50), dm:SetFlag(\"my_flag\", true), dm:MarkActiveInteractableUsed())");
            sb.AppendLine("end");
            sb.AppendLine();
            sb.AppendLine("function GetDescription(dm)");
            sb.AppendLine("    return \"\"");
            sb.AppendLine("end");
            return sb.ToString().Replace("\r\n", "\n");
        }

        public static string BuildPredicateLuaTemplate(string scriptName = null)
        {
            string title = string.IsNullOrWhiteSpace(scriptName) ? "NewPredicate" : scriptName.Trim();
            var sb = new StringBuilder();
            sb.AppendLine($"-- {title}.lua");
            sb.AppendLine("-- 대화 라우터 특수 조건 Predicate (읽기 전용 ctx API만 사용)");
            sb.AppendLine();
            sb.AppendLine("function Evaluate(ctx)");
            sb.AppendLine("    -- 예시: return ctx:GetFlag(\"killed_boss_1\") and ctx:QueryCondition(\"gold\", \"\", \">=\", \"100\")");
            sb.AppendLine("    return true");
            sb.AppendLine("end");
            return sb.ToString().Replace("\r\n", "\n");
        }
    }
}
