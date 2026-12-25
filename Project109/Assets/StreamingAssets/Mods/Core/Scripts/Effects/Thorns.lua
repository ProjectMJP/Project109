local effect = {}

function effect:OnInit(effectBase)
    self.base = effectBase
end

-- 돌진(DamageFlag.Charge) 공격 시 내 가시 수치만큼 추가 피해 (0칸 인접 시전 포함)
function effect:OnBeforeDealDamage(damageInfo)
    if self.base == nil or self.base.currentStack <= 0 then return damageInfo end
    if damageInfo.damageFlags:HasFlag(EventStructs.DamageFlag.Charge) then
        damageInfo.baseDamageAmount = damageInfo.baseDamageAmount + self.base.currentStack
    end
    return damageInfo
end

-- 거리 무관 모든 직접 공격 피격 시 반사 피해 (Reflected/Collision/NoTargetEvents/HPLoss 제외)
function effect:OnAfterTakeDamage(damageInfo)
    if self.base == nil or self.base.currentStack <= 0 then return end
    local target = self.base.target
    local attacker = damageInfo.caster
    if target == nil or attacker == nil or attacker == target or attacker.isDead then return end

    local flags = damageInfo.damageFlags
    if flags:HasFlag(EventStructs.DamageFlag.NoTargetEvents)
        or flags:HasFlag(EventStructs.DamageFlag.Reflected)
        or flags:HasFlag(EventStructs.DamageFlag.Collision)
        or flags:HasFlag(EventStructs.DamageFlag.HPLoss) then
        return
    end

    local mult = 1
    if target.effectManager ~= nil and target.effectManager:HasEffect("IndomitableCounter") then
        mult = 2
    end

    local dmg = self.base.currentStack * mult
    if dmg <= 0 then return end

    local reflectedDmgInfo = EventStructs.DamageInfo(target, attacker, dmg, EventStructs.DamageFlag.Reflected)
    if DamageTypes ~= nil then
        local tid = DamageTypes.GetId("Reflected")
        if tid >= 0 then reflectedDmgInfo.damageTypeID = tid end
    end
    attacker:TakeDamage(reflectedDmgInfo)

    -- 가시철조망(BarbedWire) 활성 시 반사 피해 적중 대상에게 출혈 2 부여
    if not attacker.isDead and target.effectManager ~= nil and target.effectManager:HasEffect("BarbedWire") then
        attacker:TakeEffect(target, "Bleeding", 2, 3)
    end
end

function effect:GetDescription(effectBase, template)
    local stack = math.floor(effectBase.currentStack)
    return (template:gsub("{stacks}", tostring(stack)))
end

return effect
