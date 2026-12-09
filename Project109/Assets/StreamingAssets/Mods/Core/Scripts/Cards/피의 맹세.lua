local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{hpLoss}", tostring(cardBase:GetFormattedValue("hpLoss")))
                    :gsub("{frenzy}", tostring(cardBase:GetFormattedValue("frenzy"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local hpLoss = self.base:GetEffectiveValue("hpLoss")
    local frenzy = math.floor(self.base:GetEffectiveValue("frenzy"))

    caster:TakeDamage(EventStructs.DamageInfo(caster, caster, hpLoss, EventStructs.DamageFlag.HPLoss))
    if not caster.isDead then
        caster:TakeEffect(caster, "Frenzy", frenzy, 0)
        caster:TakeEffect(caster, "BloodOath", 1, 1)
    end
end

return card