local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield")))
                    :gsub("{vigor}", tostring(cardBase:GetFormattedValue("vigor"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local shield = self.base:GetEffectiveValue("shield")
    local vigor = math.floor(self.base:GetEffectiveValue("vigor"))
    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
    caster:TakeEffect(caster, "Vigor", vigor, 1)
end

return card