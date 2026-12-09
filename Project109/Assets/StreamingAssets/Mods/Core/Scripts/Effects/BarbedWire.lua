local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
