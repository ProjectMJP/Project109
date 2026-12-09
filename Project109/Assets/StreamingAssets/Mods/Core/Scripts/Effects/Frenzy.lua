local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    if self.base ~= nil then
        self.base.currentStack = math.max(0, math.floor(stack or 1))
    end
end

function effect:OnStacked(effectInstance, stack, duration)
    if self.base ~= nil then
        local maxStack = self.base.Data ~= nil and self.base.Data.maxStack or 9999
        self.base.currentStack = math.min(self.base.currentStack + math.max(0, math.floor(stack or 1)), maxStack)
    end
end

function effect:GetDescription(effectBase, template)
    local stack = math.floor(effectBase.currentStack)
    return (template:gsub("{stacks}", tostring(stack)))
end

return effect
