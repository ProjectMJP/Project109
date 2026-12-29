local enemy = {}

local PATTERN = {
    "적_거인의 휩쓸기",
    "적_위압의 태세",
    "적_대지 분쇄"
}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.stepIndex = 0
end

function enemy:OnCardExecuted(character, cardId)
    self.stepIndex = (self.stepIndex or 0) + 1
end

function enemy:Evaluate(character)
    local idx = ((self.stepIndex or 0) % #PATTERN) + 1
    local cardId = PATTERN[idx]
    if cardId == "적_위압의 태세" then
        local dist = self.controller ~= nil and self.controller:GetDistanceToPriorityHostile() or 99
        if dist <= 3 then
            return { cardId = cardId, advanceBeforeCast = false }
        elseif dist <= 5 then
            return { cardId = cardId, advanceBeforeCast = true }
        end
        return { cardId = "적_거인의 휩쓸기", advanceBeforeCast = false }
    end
    return { cardId = cardId, advanceBeforeCast = false }
end

function enemy:ChooseCard(character)
    return self:Evaluate(character).cardId
end

return enemy
