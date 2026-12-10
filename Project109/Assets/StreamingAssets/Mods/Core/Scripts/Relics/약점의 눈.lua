local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnBeforeDealDamage(info)
    if self.owner == nil or self.owner.character == nil then return info end
    local ownerChar = self.owner.character
    if info.caster == ownerChar and info.target ~= nil and not info.damageFlags:HasFlag(EventStructs.DamageFlag.HPLoss) then
        local debuffCount = info.target:GetDebuffKindCount()
        if debuffCount > 0 then
            info.damageMultiplier = info.damageMultiplier * (1.0 + (0.1 * debuffCount))
        end
    end
    return info
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
