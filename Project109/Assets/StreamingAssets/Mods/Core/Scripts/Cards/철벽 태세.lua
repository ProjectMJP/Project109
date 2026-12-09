local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield")))
                    :gsub("{fortress}", tostring(cardBase:GetFormattedValue("fortress"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local shield = self.base:GetEffectiveValue("shield")
    local fortress = math.floor(self.base:GetEffectiveValue("fortress"))
    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
    caster:TakeEffect(caster, "Fortress", fortress, 1)
end

return card