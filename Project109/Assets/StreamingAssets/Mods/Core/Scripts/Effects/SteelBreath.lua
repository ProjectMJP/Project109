local effect = {}

local DEFAULT_DURATION = 3.0
local MODIFIER_SOURCE_ID = "Effect_SteelBreath"
local REGEN_PERCENT_BONUS = 0.25

local function resolveDuration(duration)
    if duration ~= nil and duration > 0 and duration < 999 then
        return duration
    end
    return DEFAULT_DURATION
end

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    local d = resolveDuration(duration)
    if self.base ~= nil then
        self.base.duration = d
        self.base.currentDuration = d
    end
    if target ~= nil then
        target:AddOrRefreshStatModifier(
            MODIFIER_SOURCE_ID,
            EventStructs.StatModifierTarget.StaminaRegen,
            EventStructs.StatModifierOp.Percent,
            REGEN_PERCENT_BONUS,
            EventStructs.StatModifierLifetime.DurationSeconds,
            d,
            true
        )
    end
end

function effect:OnStacked(effectInstance, stack, duration)
    if self.base == nil then return end
    local d = resolveDuration(duration)
    local newDur = math.max(self.base.currentDuration, d)
    self.base.duration = math.max(self.base.duration, newDur)
    self.base.currentDuration = newDur
    if self.base.target ~= nil then
        self.base.target:AddOrRefreshStatModifier(
            MODIFIER_SOURCE_ID,
            EventStructs.StatModifierTarget.StaminaRegen,
            EventStructs.StatModifierOp.Percent,
            REGEN_PERCENT_BONUS,
            EventStructs.StatModifierLifetime.DurationSeconds,
            newDur,
            true
        )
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
