local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
    if cardBase ~= nil then
        cardBase:AddTag("Finale")
    end
end

function card:GetDescription(cardBase, template)
    local baseDamage = cardBase:GetFormattedValue("damage")
    local collisionDmg = math.floor(baseDamage * 0.5)
    return (template:gsub("{damage}", tostring(baseDamage)):gsub("{collisionDamage}", tostring(collisionDmg)))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if cardInfo.targets ~= nil and cardInfo.targets.Count > 0 then
        local target = cardInfo.targets[0]
        local baseDamage = self.base:GetEffectiveValue("damage")

        -- 1. 기본 타격
        local dmgInfo = EventStructs.DamageInfo(caster, target, baseDamage, EventStructs.DamageFlag.Normal)
        dmgInfo = target:TakeDamage(dmgInfo)

        -- 2. 넉백 및 C# 중앙 충돌 정산
        if not target.isDead then
            target:KnockbackFrom(caster, 1, dmgInfo.finalDamageAmount)
        end
    end
end

return card

