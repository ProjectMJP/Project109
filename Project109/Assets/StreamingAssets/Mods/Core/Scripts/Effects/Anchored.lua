local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    -- 고정(Anchored)은 Character.IsAnchored() 및 IsVoluntaryMoveBlocked()로 자발적 이동·수동 회전을 직접 차단합니다.
end

-- 다음 내 턴 시작 시 고정(Anchored) 해제
function effect:OnTurnStart()
    if self.base == nil or self.base.target == nil then return end
    local target = self.base.target
    if target.effectManager ~= nil then
        target.effectManager:RemoveEffect(self.base)
    end
end

function effect:OnRemoved()
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
