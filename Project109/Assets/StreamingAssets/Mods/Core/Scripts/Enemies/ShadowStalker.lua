local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.turnCount = 0
    self.attackStep = 0
end

-- 특성(그림자 밟기): 2턴마다 턴 시작 시 플레이어 정후면 1방향 빈 타일로 순간이동
function enemy:OnTurnStart()
    if self.character == nil or self.character.isDead or self.character.characterMove == nil then return end
    if GameMap.current == nil or self.controller == nil then return end

    self.turnCount = (self.turnCount or 0) + 1
    if self.turnCount % 2 == 1 then
        local hostile = self.controller:FindPriorityHostile()
        if hostile ~= nil and not hostile.isDead then
            local backTile = GameMap.current:GetDirectBackTile(hostile, self.character)
            if backTile ~= nil then
                local lookDir = HexMath.DirectionFromCoords(backTile:GetCoord(), hostile:GetGridPosition(), self.character.characterMove.facingDirection)
                self.character.characterMove:TeleportToTile(backTile, lookDir)
            end
        end
    end
end

function enemy:OnCardExecuted(character, cardId)
    self.attackStep = (self.attackStep or 0) + 1
end

function enemy:ChooseCard(character)
    if ((self.attackStep or 0) + 1) % 2 == 1 then
        return "적_배후 일섬"
    end
    return "적_연속 베기"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character), advanceBeforeCast = false }
end

return enemy
