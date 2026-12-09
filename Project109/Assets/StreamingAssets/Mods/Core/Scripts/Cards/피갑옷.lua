local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{hpLoss}", tostring(cardBase:GetFormattedValue("hpLoss")))
                    :gsub("{shield}", tostring(cardBase:GetFormattedValue("shield"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local hpLoss = self.base:GetEffectiveValue("hpLoss")
    local shield = self.base:GetEffectiveValue("shield")

    caster:TakeDamage(EventStructs.DamageInfo(caster, caster, hpLoss, EventStructs.DamageFlag.HPLoss))
    if not caster.isDead then
        caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
    end
end

return card