local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local shield = self.base:GetEffectiveValue("shield")
    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
    caster:TakeEffect(caster, "IndomitableCounter", 1, 1)
end

return card