local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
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
            local isCollided = target:KnockbackFrom(caster, 1, dmgInfo.finalDamageAmount)
            if isCollided and not target.isDead then
                -- 방어도 완전 파괴
                target.shield = 0
            end
        end
    end
end

return card

