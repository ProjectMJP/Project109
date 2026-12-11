local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{selfDamage}", tostring(cardBase:GetFormattedValue("selfDamage")))
                    :gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{bleed}", tostring(cardBase:GetFormattedValue("bleed"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local selfDmg = self.base:GetEffectiveValue("selfDamage")
    local dmg = self.base:GetEffectiveValue("damage")
    local bleed = math.floor(self.base:GetEffectiveValue("bleed"))

    -- 자가 피해 (실드 상쇄, 피격 시너지 정상 발동; 혈기 제어 특수 강화 시 0으로 생략)
    if selfDmg > 0 then
        local selfInfo = EventStructs.DamageInfo(caster, caster, selfDmg, EventStructs.DamageFlag.NoCasterEvents)
        selfInfo:SetIgnoreFacing()
        caster:TakeDamage(selfInfo)
        if caster.isDead then return end
    end

    local hitCount = 0
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
                hitCount = hitCount + 1
                if not target.isDead then
                    target:TakeEffect(caster, "Bleeding", bleed, 3.0)
                end
            end
        end
    end

    local frenzyGain = math.floor(hitCount / 2)
    if frenzyGain > 0 and not caster.isDead then
        caster:TakeEffect(caster, "Frenzy", frenzyGain, 0)
    end
end

return card