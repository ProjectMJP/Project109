local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    local hpLoss = cardBase:GetFormattedValue("hpLoss")
    return (template:gsub("{hpLoss}", tostring(hpLoss)))
end

function card:OnTurnEndInHand(cardBase, caster, battleDeck)
    if caster == nil or caster.isDead then return end
    local hpLoss = self.base:GetEffectiveValue("hpLoss")
    caster:TakeDamage(EventStructs.DamageInfo(caster, caster, hpLoss, EventStructs.DamageFlag.HPLoss))
end

function card:Execute(cardInfo)
end

return card
