local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAfterTakeDamage(damageInfo)
    if self.base == nil or self.base.currentStack <= 0 then return end
    local target = self.base.target
    if target == nil or target.isDead then return end

    local flags = damageInfo.damageFlags
    if flags:HasFlag(EventStructs.DamageFlag.NoTargetEvents)
        or flags:HasFlag(EventStructs.DamageFlag.Reflected) then
        return
    end

    if damageInfo.caster == nil or damageInfo.caster == target then return end
    if damageInfo.shieldDamageAmount <= 0 then return end

    self.base.currentStack = self.base.currentStack - 1
    target:TakeStamina(target, 10, EventStructs.StaminaFlag.OverStamina)

    if self.base.currentStack <= 0 then
        if target.effectManager ~= nil then
            target.effectManager:RemoveEffect(self.base)
        end
    else
        if target.effectManager ~= nil then
            target.effectManager:NotifyEffectUpdated(self.base)
        end
    end
end

function effect:GetDescription(effectBase, template)
    local stack = math.floor(effectBase.currentStack)
    return (template:gsub("{stacks}", tostring(stack)))
end

return effect
