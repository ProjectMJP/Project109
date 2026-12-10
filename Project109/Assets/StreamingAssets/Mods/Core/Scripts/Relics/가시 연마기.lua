local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    if owner ~= nil and owner.character ~= nil then
        owner.character.reflectedShieldDoubleCount = owner.character.reflectedShieldDoubleCount + 1
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    if targetOwner ~= nil and targetOwner.character ~= nil then
        targetOwner.character.reflectedShieldDoubleCount = math.max(0, targetOwner.character.reflectedShieldDoubleCount - 1)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
