local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.bonusDrawNextTurn = false
end

function relic:OnBattleStart()
    self.bonusDrawNextTurn = false
end

function relic:OnTurnEnd()
    if self.owner == nil or self.owner.character == nil then return end
    self.bonusDrawNextTurn = self.owner.character.curStamina >= 40
end

function relic:OnTurnStart()
    if not self.bonusDrawNextTurn then return end
    self.bonusDrawNextTurn = false
    if self.owner == nil or self.owner.character == nil or self.owner.character.isDead then return end
    if self.owner.character.activeBattleDeck ~= nil then
        self.owner.character.activeBattleDeck:DrawCards(1)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
