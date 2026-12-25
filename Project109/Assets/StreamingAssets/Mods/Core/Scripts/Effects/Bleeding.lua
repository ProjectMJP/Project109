local effect = {}

local DEFAULT_CYCLE_DURATION = 3.0

local function resolveCycleDuration(duration)
    if duration == nil or duration <= 0 or duration >= 999 then
        return DEFAULT_CYCLE_DURATION
    end
    return duration
end

local function applyStepBleedDamage(self)
    local target = self.base.target
    if target == nil or target.isDead then return end

    local stack = self.base.currentStack
    if stack <= 0 then return end

    local dmgInfo = EventStructs.DamageInfo(self.base.caster, target, stack, EventStructs.DamageFlag.HPLoss)
    if DamageTypes ~= nil then
        local tid = DamageTypes.GetId("Bleeding")
        if tid >= 0 then dmgInfo.damageTypeID = tid end
    end
    target:TakeDamage(dmgInfo)
end

function effect:OnInit(effectBase)
    self.base = effectBase
    self.cycleDuration = DEFAULT_CYCLE_DURATION
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    local d = resolveCycleDuration(duration)
    self.cycleDuration = d
    self.base.duration = d
    self.base.currentDuration = d
end

function effect:OnStacked(effectInstance, stack, duration)
    local maxStack = self.base.Data ~= nil and self.base.Data.maxStack or 2147483647
    self.base.currentStack = math.min(self.base.currentStack + stack, maxStack)
    local d = resolveCycleDuration(duration)
    self.cycleDuration = d
    self.base.duration = d
    self.base.currentDuration = d
end

-- [P1-03] 타일 1칸 스텝 진입 시 기존 보유 출혈 정산 (Teleport 제외, 직선 거리 일괄 계산 폐기)
function effect:OnMoveStep()
    applyStepBleedDamage(self)
end

function effect:OnAfterUseCard(info)
    local target = self.base.target
    if target == nil or target.isDead then return end

    local stack = self.base.currentStack
    if stack <= 0 then return end

    local dmgInfo = EventStructs.DamageInfo(self.base.caster, target, stack, EventStructs.DamageFlag.HPLoss)
    if DamageTypes ~= nil then
        local tid = DamageTypes.GetId("Bleeding")
        if tid >= 0 then dmgInfo.damageTypeID = tid end
    end
    target:TakeDamage(dmgInfo)
end

function effect:OnTimeOut()
    self.base.currentStack = self.base.currentStack - 1
    if self.base.currentStack > 0 then
        local d = self.cycleDuration or DEFAULT_CYCLE_DURATION
        self.base.duration = d
        self.base.currentDuration = d
    end
end

function effect:GetDescription(effectBase, template)
    local stack = math.floor(effectBase.currentStack)
    return (template:gsub("{stacks}", tostring(stack)):gsub("{damage}", tostring(stack)))
end

return effect
