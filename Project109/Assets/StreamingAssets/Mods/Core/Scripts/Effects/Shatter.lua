local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:GetDescription(effectBase, template)
    local stack = math.floor(effectBase.currentStack)
    local percent = stack * 25
    return (template:gsub("{stacks}", tostring(stack)):gsub("{percent}", tostring(percent)))
end

return effect
