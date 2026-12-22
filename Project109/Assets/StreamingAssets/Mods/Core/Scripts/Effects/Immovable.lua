-- Immovable.lua
-- 강제 이동(넉백) 면역 상시 버프.
-- 실제 넉백 면역 및 제자리 벽 충돌 피해 정산은 Character.IsKnockbackImmune(effectManager:HasEffect("Immovable"))에서 단일 판정됩니다.
local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
