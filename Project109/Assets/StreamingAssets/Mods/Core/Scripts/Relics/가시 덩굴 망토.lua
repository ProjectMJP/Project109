local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnBattleStart()
    if self.owner == nil or self.owner.character == nil or self.owner.character.isDead then return end
    local ownerChar = self.owner.character
    ownerChar:TakeEffect(ownerChar, "Thorns", 3, 999)
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
