local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAfterTakeDamage(damageInfo)
    if self.base == nil or self.base.target == nil or self.base.target.isDead then return end
    if damageInfo.damageFlags:HasFlag(EventStructs.DamageFlag.HPLoss) then return end
    if damageInfo.hpDamageAmount <= 0 then return end

    local gain = 1
    if damageInfo.hpDamageAmount >= 12 then
        gain = 2
    end
    local total = gain * math.max(1, self.base.currentStack)
    self.base.target:TakeEffect(self.base.target, "Frenzy", total, 0)
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
