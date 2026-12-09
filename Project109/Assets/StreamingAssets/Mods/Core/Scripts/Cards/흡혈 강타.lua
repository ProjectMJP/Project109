local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{damagePerStack}", tostring(cardBase:GetFormattedValue("damagePerStack")))
                    :gsub("{healPerStack}", tostring(cardBase:GetFormattedValue("healPerStack"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or cardInfo.targets == nil then return end
    local baseDmg = self.base:GetEffectiveValue("damage")
    local dmgPerStack = self.base:GetEffectiveValue("damagePerStack")
    local healPerStack = self.base:GetEffectiveValue("healPerStack")

    for i = 0, cardInfo.targets.Count - 1 do
        local target = cardInfo.targets[i]
        if target ~= nil and not target.isDead then
            local consumedBleed = target:ConsumeAllEffectStacks("Bleeding")
            local totalDmg = baseDmg + (consumedBleed * dmgPerStack)
            local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, totalDmg, EventStructs.DamageFlag.Normal))
            local healAmount = consumedBleed * healPerStack
            if result.isFatal or target.isDead then
                healAmount = healAmount * 2
            end
            if healAmount > 0 and not caster.isDead then
                caster:TakeHeal(EventStructs.HealInfo(caster, caster, healAmount, EventStructs.HealFlag.Normal))
            end
        end
    end
end

return card