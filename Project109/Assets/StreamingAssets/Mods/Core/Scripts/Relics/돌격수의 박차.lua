local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnBeforeDealDamage(info)
    if self.owner == nil or self.owner.character == nil then return info end
    local ownerChar = self.owner.character
    if info.caster == ownerChar and info.damageFlags:HasFlag(EventStructs.DamageFlag.Charge) then
        local moved = ownerChar.lastDashMovedTiles
        if moved > 0 then
            info.baseDamageAmount = info.baseDamageAmount + (moved * 6)
        end
    end
    return info
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
