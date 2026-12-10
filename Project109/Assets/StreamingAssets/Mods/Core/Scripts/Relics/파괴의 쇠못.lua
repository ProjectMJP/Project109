local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnAfterCollision(info)
    if self.owner == nil or self.owner.character == nil then return end
    local ownerChar = self.owner.character
    if info == nil or info.caster ~= ownerChar then return end
    if info.target == nil or info.target.isDead then return end

    info.target:ReduceShield(10)
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
