local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAfterCollision(info)
    if self.base == nil or self.base.target == nil then return end
    local owner = self.base.target
    local victim = info.target
    if victim == nil or victim.isDead or victim == owner then return end

    victim:TakeEffect(owner, "Slow", 1, 3.0)
    victim:TakeEffect(owner, "Bleeding", 2 * math.max(1, self.base.currentStack), 3.0)
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
