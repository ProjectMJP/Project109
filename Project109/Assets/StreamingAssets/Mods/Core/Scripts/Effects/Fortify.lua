local effect = {}

local MOD_MOVE_ID = "Effect_Fortify_Move"
local MOD_STAM_ID = "Effect_Fortify_Stamina"

local function applyModifiers(target, stacks)
    if target == nil then return end
    local count = math.max(1, stacks or 1)
    target:AddOrRefreshStatModifier(
        MOD_MOVE_ID,
        EventStructs.StatModifierTarget.MoveRange,
        EventStructs.StatModifierOp.Flat,
        -1 * count,
        EventStructs.StatModifierLifetime.Permanent,
        0,
        true
    )
    target:AddOrRefreshStatModifier(
        MOD_STAM_ID,
        EventStructs.StatModifierTarget.MaxStamina,
        EventStructs.StatModifierOp.Flat,
        40 * count,
        EventStructs.StatModifierLifetime.Permanent,
        0,
        true
    )
end

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    applyModifiers(target, stack)
end

function effect:OnStacked(effectInstance, stack, duration)
    if self.base == nil then return end
    self.base.currentStack = self.base.currentStack + math.max(1, stack or 1)
    applyModifiers(self.base.target, self.base.currentStack)
end

function effect:OnTurnStart()
    if self.base == nil or self.base.target == nil or self.base.target.isDead then return end
    local target = self.base.target
    local shieldAmt = 10 * math.max(1, self.base.currentStack)
    target:TakeShield(EventStructs.ShieldInfo(target, target, shieldAmt, 1))
end

function effect:OnRemoved()
    if self.base ~= nil and self.base.target ~= nil then
        self.base.target:RemoveStatModifier(MOD_MOVE_ID)
        self.base.target:RemoveStatModifier(MOD_STAM_ID)
    end
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
