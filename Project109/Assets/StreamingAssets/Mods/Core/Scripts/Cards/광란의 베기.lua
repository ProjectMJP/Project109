local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or cardInfo.targets == nil then return end
    local dmg = self.base:GetEffectiveValue("damage")

    local extraHit = false
    if caster:GetEffectStack("Frenzy") >= 1 then
        if caster.isFreeFrenzyThisTurn then
            extraHit = true
        elseif caster:ConsumeEffectStack("Frenzy", 1) >= 1 then
            extraHit = true
        end
    end

    for i = 0, cardInfo.targets.Count - 1 do
        local target = cardInfo.targets[i]
        if target ~= nil and not target.isDead then
            target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
            if extraHit and not target.isDead and not caster.isDead then
                target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
            end
        end
    end
end

return card