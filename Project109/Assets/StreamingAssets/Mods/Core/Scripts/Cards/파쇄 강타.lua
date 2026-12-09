local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{knockback}", tostring(cardBase:GetFormattedValue("knockback"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                local dmgInfo = EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal)
                dmgInfo.shieldMultiplier = 2.0
                local result = target:TakeDamage(dmgInfo)
                if not target.isDead then
                    target:KnockbackFrom(caster, kb, result.finalDamageAmount, 2.5, 1.0)
                end
            end
        end
    end
end

return card