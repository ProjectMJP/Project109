local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnBeforeTakeDamage(info)
    if self.owner == nil or self.owner.character == nil then return info end
    local ownerChar = self.owner.character
    if info.target == ownerChar and ownerChar.effectManager ~= nil and ownerChar.effectManager:HasEffect("Anchored") then
        info.damageMultiplier = info.damageMultiplier * 0.8
    end
    return info
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
