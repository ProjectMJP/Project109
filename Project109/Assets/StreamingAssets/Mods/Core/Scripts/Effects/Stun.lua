local effect = {}

local DEFAULT_DURATION = 2.0

local function resolveDuration(duration)
    if duration == nil or duration <= 0 or duration >= 999 then
        return DEFAULT_DURATION
    end
    return duration
end

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    if self.base == nil then return end
    local d = resolveDuration(duration)
    self.base.currentStack = 1
    self.base.duration = d
    self.base.currentDuration = d
end

function effect:OnStacked(effectInstance, stack, duration)
    if self.base == nil then return end
    -- 재부여 시 합산 금지, 잔여 시간 최댓값(Max) 갱신만 허용
    local d = resolveDuration(duration)
    local newDur = math.max(self.base.currentDuration, d)
    self.base.currentStack = 1
    self.base.duration = math.max(self.base.duration, newDur)
    self.base.currentDuration = newDur
end

function effect:OnTimeOut()
    if self.base == nil then return end
    self.base.currentStack = 0
end

function effect:GetDescription(effectBase, template)
    local remaining = math.max(0, effectBase.currentDuration or 0)
    local formatted = string.format("%.1f", remaining)
    return (template:gsub("{duration}", formatted):gsub("{stacks}", formatted))
end

return effect
