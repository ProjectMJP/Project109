local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnBeforeGiveEffect(info)
    if self.base == nil or self.base.currentStack <= 0 then return info end
    if info.effect ~= nil and info.effect.Data ~= nil and info.effect.Data.effectName == "Bleeding" then
        info.bonusStack = info.bonusStack + (2 * self.base.currentStack)
    end
    return info
end

function effect:OnTurnEnd()
    if self.base ~= nil and self.base.target ~= nil and self.base.target.effectManager ~= nil then
        self.base.target.effectManager:RemoveEffect(self.base)
    end
end

function effect:GetDescription(effectBase, template)
    local bonus = math.floor(effectBase.currentStack) * 2
    return (template:gsub("{bonus}", tostring(bonus)))
end

return effect
