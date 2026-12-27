local effect = {}

local MODIFIER_SOURCE_ID = "Effect_MoveBoost"

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    if target ~= nil then
        target:AddOrRefreshStatModifier(
            MODIFIER_SOURCE_ID,
            EventStructs.StatModifierTarget.MoveRange,
            EventStructs.StatModifierOp.Flat,
            1,
            EventStructs.StatModifierLifetime.Permanent,
            0,
            true
        )
    end
end

function effect:OnTurnEnd()
    if self.base == nil or self.base.target == nil or self.base.target.effectManager == nil then return end
    local target = self.base.target

    self.base.currentStack = self.base.currentStack - 1
    if self.base.currentStack <= 0 then
        target.effectManager:RemoveEffect(self.base)
    else
        target.effectManager:NotifyEffectUpdated(self.base)
    end
end

function effect:OnRemoved()
    if self.base ~= nil and self.base.target ~= nil then
        self.base.target:RemoveStatModifier(MODIFIER_SOURCE_ID)
    end
end

function effect:GetDescription(effectBase, template)
    local stack = math.floor(effectBase.currentStack)
    return (template:gsub("{stacks}", tostring(stack)))
end

return effect
