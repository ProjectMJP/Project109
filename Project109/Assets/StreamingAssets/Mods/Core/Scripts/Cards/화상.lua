local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    local dmg = cardBase:GetFormattedValue("damage")
    return (template:gsub("{damage}", tostring(dmg)))
end

function card:OnTurnEndInHand(cardBase, caster, battleDeck)
    if caster ~= nil and not caster.isDead then
        local dmg = self.base:GetEffectiveValue("damage")
        local dmgInfo = EventStructs.DamageInfo(caster, caster, dmg, EventStructs.DamageFlag.NoEvents)
        if DamageTypes ~= nil then
            local tid = DamageTypes.GetId("Burn")
            if tid >= 0 then dmgInfo.damageTypeID = tid end
        end
        dmgInfo:SetIgnoreFacing()
        caster:TakeDamage(dmgInfo)
    end
    if battleDeck ~= nil and self.base ~= nil then
        battleDeck:ExhaustCard(self.base)
    end
end

function card:Execute(cardInfo)
end

return card
