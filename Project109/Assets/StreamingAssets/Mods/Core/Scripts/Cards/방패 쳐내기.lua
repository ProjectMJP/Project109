local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{shield}", tostring(cardBase:GetFormattedValue("shield")))
                    :gsub("{bonusShield}", tostring(cardBase:GetFormattedValue("bonusShield"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local dmg = self.base:GetEffectiveValue("damage")
    local shield = self.base:GetEffectiveValue("shield")
    local bonusShield = self.base:GetEffectiveValue("bonusShield")

    local anyIntendingAttack = false
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                if target:IsIntendingAttack() then
                    anyIntendingAttack = true
                end
                target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
            end
        end
    end

    local totalShield = anyIntendingAttack and (shield + bonusShield) or shield
    if not caster.isDead then
        caster:TakeShield(EventStructs.ShieldInfo(caster, caster, totalShield, 1))
    end
end

return card