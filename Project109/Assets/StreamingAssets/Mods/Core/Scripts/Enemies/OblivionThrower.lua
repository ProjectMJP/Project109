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
    local hostile = self.controller ~= nil and self.controller:FindPriorityHostile() or nil
    if hostile ~= nil and character ~= nil then
        local dist = HexMath.Distance(character:GetGridPosition(), hostile:GetGridPosition())
        if dist <= 1 then
            return "적_후퇴 투척"
        end
    end

    if ((self.executedCount or 0) + 1) % 2 == 0 then
        return "적_출혈 뼈 투창"
    end
    return "적_뼈 투창"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character), advanceBeforeCast = false }
end

return enemy
