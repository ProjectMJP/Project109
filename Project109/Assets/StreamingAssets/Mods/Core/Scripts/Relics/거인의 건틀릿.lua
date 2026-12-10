local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    if owner ~= nil and owner.character ~= nil then
        owner.character.collisionWallDamageRatioBonus = owner.character.collisionWallDamageRatioBonus + 0.25
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    if targetOwner ~= nil and targetOwner.character ~= nil then
        targetOwner.character.collisionWallDamageRatioBonus = math.max(0, targetOwner.character.collisionWallDamageRatioBonus - 0.25)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
