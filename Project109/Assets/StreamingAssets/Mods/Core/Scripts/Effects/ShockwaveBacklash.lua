local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    if target ~= nil then
        target.isShockwaveBacklashActive = true
    end
end

function effect:OnRemoved()
    if self.base ~= nil and self.base.target ~= nil then
        self.base.target.isShockwaveBacklashActive = false
    end
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
