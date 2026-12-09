local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{knockback}", tostring(cardBase:GetFormattedValue("knockback")))
                    :gsub("{staminaRefund}", tostring(cardBase:GetFormattedValue("staminaRefund"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    local refund = self.base:GetEffectiveValue("staminaRefund")
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal))
                if not target.isDead then
                    local collided = target:KnockbackFrom(caster, kb, result.finalDamageAmount)
                    if collided and caster ~= nil and not caster.isDead then
                        caster:TakeStamina(caster, refund, EventStructs.StaminaFlag.OverStamina)
                    end
                end
            end
        end
    end
end

return card