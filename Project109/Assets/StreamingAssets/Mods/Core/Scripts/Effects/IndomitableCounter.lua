local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAfterTakeDamage(damageInfo)
    if self.base == nil or self.base.target == nil or self.base.target.isDead then return end
    local target = self.base.target
    local attacker = damageInfo.caster
    if attacker == nil or attacker == target or attacker.isDead then return end

    local flags = damageInfo.damageFlags
    if flags:HasFlag(EventStructs.DamageFlag.NoTargetEvents)
        or flags:HasFlag(EventStructs.DamageFlag.Reflected)
        or flags:HasFlag(EventStructs.DamageFlag.Collision)
        or flags:HasFlag(EventStructs.DamageFlag.HPLoss) then
        return
    end

    -- 근접 공격자(육각 거리 1) 1칸 넉백
    local dist = HexMath.Distance(target:GetGridPosition(), attacker:GetGridPosition())
    if dist <= 1 then
        attacker:KnockbackFrom(target, 1, 0)
    end
end

function effect:OnTurnStart()
    if self.base ~= nil and self.base.target ~= nil and self.base.target.effectManager ~= nil then
        self.base.target.effectManager:RemoveEffect(self.base)
    end
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
