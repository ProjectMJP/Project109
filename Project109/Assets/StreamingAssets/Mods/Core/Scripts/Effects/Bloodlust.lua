local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAfterDealDamage(damageInfo)
    if self.base == nil or self.base.currentStack <= 0 then return end
    local owner = self.base.target
    local victim = damageInfo.target
    if owner == nil or victim == nil or victim == owner or victim.isDead then return end

    local flags = damageInfo.damageFlags
    if flags:HasFlag(EventStructs.DamageFlag.Reflected)
        or flags:HasFlag(EventStructs.DamageFlag.Collision)
        or flags:HasFlag(EventStructs.DamageFlag.Preview) then
        return
    end

    if damageInfo.finalDamageAmount > 0 then
        victim:TakeEffect(owner, "Bleeding", self.base.currentStack, 3.0)
    end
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
