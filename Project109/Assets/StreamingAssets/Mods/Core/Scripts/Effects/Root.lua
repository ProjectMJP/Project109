local effect = {}

local DEFAULT_DURATION = 2.0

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
end

function effect:OnStacked(effectInstance, stack, duration)
    if self.base == nil then return end
    local d = resolveDuration(duration)
    local newDur = math.max(self.base.currentDuration, d)
    self.base.duration = math.max(self.base.duration, newDur)
    self.base.currentDuration = newDur
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect
