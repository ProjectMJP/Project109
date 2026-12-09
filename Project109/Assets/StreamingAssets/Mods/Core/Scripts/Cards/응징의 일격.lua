local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{maxBonus}", tostring(cardBase:GetFormattedValue("maxBonus"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or cardInfo.targets == nil then return end
    local baseDmg = self.base:GetEffectiveValue("damage")
    local maxBonus = self.base:GetEffectiveValue("maxBonus")
    local blockedBonus = math.min(maxBonus, UnityEngine.Mathf.RoundToInt(caster.shieldBlockedDamageSinceLastTurnEnd))
    local totalDmg = baseDmg + blockedBonus

    for i = 0, cardInfo.targets.Count - 1 do
        local target = cardInfo.targets[i]
        if target ~= nil and not target.isDead then
            target:TakeDamage(caster, totalDmg, EventStructs.DamageFlag.Normal)
        end
    end
end

return card