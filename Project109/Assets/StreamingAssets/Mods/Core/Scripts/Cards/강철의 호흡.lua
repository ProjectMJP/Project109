local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield")))
                    :gsub("{duration}", tostring(cardBase:GetFormattedValue("duration"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local shield = self.base:GetEffectiveValue("shield")
    local dur = self.base:GetEffectiveValue("duration")
    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
    caster:TakeEffect(caster, "SteelBreath", 1, dur)
end

return card