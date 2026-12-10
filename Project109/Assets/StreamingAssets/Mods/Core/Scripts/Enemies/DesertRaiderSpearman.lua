local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
end

function enemy:ChooseCard(character)
    local hostile = self.controller ~= nil and self.controller:FindPriorityHostile() or nil
    if hostile ~= nil and character ~= nil then
        local dist = HexMath.Distance(character:GetGridPosition(), hostile:GetGridPosition())
        if dist <= 1 then
            return "적_창대 후퇴격"
        end
    end
    return "적_관통 투창"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character) }
end

return enemy
