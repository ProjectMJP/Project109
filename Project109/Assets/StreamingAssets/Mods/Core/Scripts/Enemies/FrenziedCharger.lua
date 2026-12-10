local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.turnCount = 0
end

function enemy:ChooseCard(character)
    self.turnCount = (self.turnCount or 0) + 1
    if self.turnCount % 3 == 0 then
        return "적_전투 포효"
    end
    return "적_무모한 돌진"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character) }
end

return enemy
