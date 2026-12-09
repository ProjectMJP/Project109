local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnBeforeTakeDamage(info)
    if info:IsFrontArc() then
        info.damageMultiplier = info.damageMultiplier * 0.7
    end
    return info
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
