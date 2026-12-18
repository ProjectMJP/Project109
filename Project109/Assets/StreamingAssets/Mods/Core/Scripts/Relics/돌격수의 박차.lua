local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnBeforeDealDamage(info)
    if self.owner == nil or self.owner.character == nil then return info end
    local ownerChar = self.owner.character
    if info.caster == ownerChar and info.damageFlags:HasFlag(EventStructs.DamageFlag.Charge) then
        local stack = ownerChar.dashMoveStack
        if stack > 0 then
            info.baseDamageAmount = info.baseDamageAmount + (stack * 6)
            if not info.damageFlags:HasFlag(EventStructs.DamageFlag.Preview) then
                ownerChar:ConsumeAllDashMoveStack()
            end
        end
    end
    return info
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
