local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{bleed}", tostring(cardBase:GetFormattedValue("bleed"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local dmg = self.base:GetEffectiveValue("damage")
    local extraBleed = math.floor(self.base:GetEffectiveValue("bleed"))
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                local hadBleed = target:GetEffectStack("Bleeding") > 0
                target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
                if hadBleed and not target.isDead then
                    target:TakeEffect(caster, "Bleeding", extraBleed, 3.0)
                    target:TriggerBleedingTickNow()
                end
            end
        end
    end
end

return card