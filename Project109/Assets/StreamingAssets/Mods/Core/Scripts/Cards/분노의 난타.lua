local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{hits}", tostring(cardBase:GetFormattedValue("hits"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or cardInfo.targets == nil then return end
    local dmg = self.base:GetEffectiveValue("damage")
    local baseHits = math.floor(self.base:GetEffectiveValue("hits"))

    local bonusHits = 0
    if caster.isFreeFrenzyThisTurn then
        bonusHits = caster:GetEffectStack("Frenzy")
    else
        bonusHits = caster:ConsumeAllEffectStacks("Frenzy")
    end

    local totalHits = baseHits + bonusHits
    for i = 0, cardInfo.targets.Count - 1 do
        local target = cardInfo.targets[i]
        if target ~= nil and not target.isDead then
            for h = 1, totalHits do
                if target.isDead or caster.isDead then break end
                target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
            end
        end
    end
end

return card