local enemy = {}

local PATTERN = {
    "적_위압의 태세",
    "적_대지 분쇄",
    "적_거인의 휩쓸기"
}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.stepIndex = 0
end

function enemy:ChooseCard(character)
    self.stepIndex = (self.stepIndex or 0) + 1
    local idx = ((self.stepIndex - 1) % #PATTERN) + 1
    return PATTERN[idx]
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character) }
end

return enemy
