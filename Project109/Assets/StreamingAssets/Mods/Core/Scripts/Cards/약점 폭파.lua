local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{bonusPerDebuff}", tostring(cardBase:GetFormattedValue("bonusPerDebuff"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local baseDmg = self.base:GetEffectiveValue("damage")
    local perDebuff = self.base:GetEffectiveValue("bonusPerDebuff")
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                local debuffKinds = target:GetDebuffKindCount()
                local totalDmg = baseDmg + (debuffKinds * perDebuff)
                target:TakeDamage(caster, totalDmg, EventStructs.DamageFlag.Normal)
            end
        end
    end
end

return card