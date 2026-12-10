local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.triggered = false
end

function relic:OnBattleStart()
    self.triggered = false
end

function relic:OnAfterTakeShield(info)
    if self.triggered then return end
    if self.owner == nil or self.owner.character == nil then return end
    local ownerChar = self.owner.character
    if ownerChar.isDead then return end
    if info == nil or info.target ~= ownerChar or info.finalShieldAmount <= 0 then return end

    self.triggered = true
    ownerChar:TakeShield(ownerChar, 6)
    if ownerChar.activeBattleDeck ~= nil then
        ownerChar.activeBattleDeck:DrawCards(1)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
