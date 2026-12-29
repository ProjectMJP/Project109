local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.executedCount = 0
end

function enemy:OnCardExecuted(character, cardId)
    self.executedCount = (self.executedCount or 0) + 1
end

function enemy:ChooseCard(character)
    local dist = self.controller ~= nil and self.controller:GetDistanceToPriorityHostile() or 99
    if dist <= 3 then
        local roll = self.controller ~= nil and self.controller:NextRandomRange(0, 100) or 100
        if roll < 25 then
            return "적_허술한 방어"
        end
    end
    return "적_녹슨 검격"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character), advanceBeforeCast = false }
end

return enemy
