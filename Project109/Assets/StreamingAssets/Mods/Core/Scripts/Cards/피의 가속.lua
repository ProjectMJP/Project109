local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{hpLoss}", tostring(cardBase:GetFormattedValue("hpLoss")))
                    :gsub("{duration}", tostring(cardBase:GetFormattedValue("duration"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local hpLoss = self.base:GetEffectiveValue("hpLoss")
    local dur = self.base:GetEffectiveValue("duration")

    caster:TakeDamage(EventStructs.DamageInfo(caster, caster, hpLoss, EventStructs.DamageFlag.HPLoss))
    if not caster.isDead then
        caster:TakeEffect(caster, "Adrenaline", 1, dur)
    end
end

return card