local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnBeforeDealDamage(info)
    if self.owner == nil or self.owner.character == nil then return info end
    local ownerChar = self.owner.character
    if info.caster == ownerChar and info.damageFlags:HasFlag(EventStructs.DamageFlag.Charge) then
        local thorns = ownerChar:GetEffectStack("Thorns")
        if thorns > 0 then
            -- Thorns.lua가 +1.0배를 더하므로 +0.5배를 추가해 총 1.5배 적용
            info.baseDamageAmount = info.baseDamageAmount + (thorns * 0.5)
        end
    end
    return info
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
