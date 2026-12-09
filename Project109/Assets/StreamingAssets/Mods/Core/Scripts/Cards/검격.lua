local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    local dmg = cardBase:GetFormattedValue("damage")
    return (template:gsub("{damage}", tostring(dmg)))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local dmg = self.base:GetEffectiveValue("damage")
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
            end
        end
    end
end

return card
