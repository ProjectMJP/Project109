local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    local shield = cardBase:GetFormattedValue("shield")
    return (template:gsub("{shield}", tostring(shield)))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local shield = self.base:GetEffectiveValue("shield")
    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
end

return card
