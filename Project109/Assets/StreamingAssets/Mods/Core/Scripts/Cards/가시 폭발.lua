local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield")))
                    :gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{thornsMult}", tostring(cardBase:GetFormattedValue("thornsMult"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local shield = self.base:GetEffectiveValue("shield")
    local baseDmg = self.base:GetEffectiveValue("damage")
    local mult = self.base:GetEffectiveValue("thornsMult")

    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
    local thorns = caster:GetEffectStack("Thorns")
    local totalDmg = baseDmg + (thorns * mult)

    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                target:TakeDamage(caster, totalDmg, EventStructs.DamageFlag.Normal)
            end
        end
    end
end

return card