local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{heal}", tostring(cardBase:GetFormattedValue("heal"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local baseDmg = self.base:GetEffectiveValue("damage")
    local heal = self.base:GetEffectiveValue("heal")
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                local lowHp = target.curCharacterStat ~= nil and target.curCharacterStat.maxHealth > 0
                    and (target.curHealth <= target.curCharacterStat.maxHealth * 0.5)
                local bleeding = target:GetEffectStack("Bleeding") > 0
                local dmg = (lowHp or bleeding) and UnityEngine.Mathf.RoundToInt(baseDmg * 1.5) or baseDmg
                local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal))
                if (result.isFatal or target.isDead) and caster ~= nil and not caster.isDead then
                    caster:TakeHeal(EventStructs.HealInfo(caster, caster, heal, EventStructs.HealFlag.Normal))
                end
            end
        end
    end
end

return card