local effect = {}

local MODIFIER_SOURCE_ID = "Effect_Anchored"

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    if target ~= nil then
        target:AddOrRefreshStatModifier(
            MODIFIER_SOURCE_ID,
            EventStructs.StatModifierTarget.MoveRange,
            EventStructs.StatModifierOp.Percent,
            -1.0,
            EventStructs.StatModifierLifetime.Permanent,
            0,
            true
        )
        target.curMoveRange = 0
    end
end

-- 다음 내 턴 시작 시 해제 및 이동력 복원
function effect:OnTurnStart()
    if self.base == nil or self.base.target == nil then return end
    local target = self.base.target
    if target.effectManager ~= nil then
        target.effectManager:RemoveEffect(self.base)
    end
    if target.curCharacterStat ~= nil then
        target:ResetMoveStat()
    end
end

function effect:OnRemoved()
    if self.base ~= nil and self.base.target ~= nil then
        self.base.target:RemoveStatModifier(MODIFIER_SOURCE_ID)
    end
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
