local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{bonusDamage}", tostring(cardBase:GetFormattedValue("bonusDamage")))
                    :gsub("{duration}", tostring(cardBase:GetFormattedValue("duration"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local baseDmg = self.base:GetEffectiveValue("damage")
    local bonusDmg = self.base:GetEffectiveValue("bonusDamage")
    local dur = self.base:GetEffectiveValue("duration")
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                local isBleeding = target:GetEffectStack("Bleeding") > 0
                local dmg = isBleeding and (baseDmg + bonusDmg) or baseDmg
                target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
                if isBleeding and not target.isDead then
                    target:TakeEffect(caster, "Vulnerable", 1, dur)
                end
            end
        end
    end
end

return card