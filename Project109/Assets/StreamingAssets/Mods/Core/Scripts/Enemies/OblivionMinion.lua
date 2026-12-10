local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.turnCount = 0
end

function enemy:ChooseCard(character)
    self.turnCount = (self.turnCount or 0) + 1
    if UnityEngine.Random.Range(0, 100) < 25 then
        return "적_허술한 방어"
    end
    return "적_녹슨 검격"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character) }
end

return enemy
