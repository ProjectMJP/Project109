local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnBeforeDealDamage(damageInfo)
    if self.base == nil or self.base.currentStack <= 0 then return damageInfo end
    local flags = damageInfo.damageFlags
    if flags:HasFlag(EventStructs.DamageFlag.NoCasterEvents)
        or flags:HasFlag(EventStructs.DamageFlag.Reflected)
        or flags:HasFlag(EventStructs.DamageFlag.Collision) then
        return damageInfo
    end

    damageInfo.baseDamageAmount = damageInfo.baseDamageAmount + 6

    -- 호버 프리뷰 시에는 카운터 미소모
    if flags:HasFlag(EventStructs.DamageFlag.Preview) then
        return damageInfo
    end

    self.base.currentStack = self.base.currentStack - 1
    if self.base.currentStack <= 0 then
        if self.base.target ~= nil and self.base.target.effectManager ~= nil then
            self.base.target.effectManager:RemoveEffect(self.base)
        end
    else
        if self.base.target ~= nil and self.base.target.effectManager ~= nil then
            self.base.target.effectManager:NotifyEffectUpdated(self.base)
        end
    end
    return damageInfo
end

function effect:OnTurnEnd()
    if self.base ~= nil and self.base.target ~= nil and self.base.target.effectManager ~= nil then
        self.base.target.effectManager:RemoveEffect(self.base)
    end
end

function effect:GetDescription(effectBase, template)
    local stack = math.floor(effectBase.currentStack)
    return (template:gsub("{stacks}", tostring(stack)))
end

return effect
