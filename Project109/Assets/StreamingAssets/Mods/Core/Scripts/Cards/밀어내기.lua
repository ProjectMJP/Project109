local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    local dmg = cardBase:GetFormattedValue("damage")
    local kb = cardBase:GetFormattedValue("knockback")
    return (template:gsub("{damage}", tostring(dmg)):gsub("{knockback}", tostring(kb)))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal))
                if not target.isDead then
                    target:KnockbackFrom(caster, kb, result.finalDamageAmount)
                end
            end
        end
    end
end

return card
