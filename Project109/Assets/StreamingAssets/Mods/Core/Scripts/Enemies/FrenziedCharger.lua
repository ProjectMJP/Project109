local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.executedCount = 0
end

function enemy:OnCardExecuted(character, cardId)
    self.executedCount = (self.executedCount or 0) + 1
end

function enemy:Evaluate(character)
    if (self.executedCount or 0) % 3 == 2 then
        local dist = self.controller ~= nil and self.controller:GetDistanceToPriorityHostile() or 99
        return { cardId = "적_전투 포효", advanceBeforeCast = (dist > 3) }
    end
    return { cardId = "적_무모한 돌진", advanceBeforeCast = false }
end

function enemy:ChooseCard(character)
    return self:Evaluate(character).cardId
end

return enemy
