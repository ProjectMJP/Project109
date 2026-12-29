local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
end

-- 사망 시 6초간 산성 장판 생성 (진입 피해 4 + 턴 종료까지 이동 비용 +1 감속)
function enemy:OnDeath(fatalDamageInfo)
    if self.character == nil or GameMap.current == nil then return end
    local coord = self.character:GetGridPosition()
    GameMap.current:SpawnTimedZone(coord, "AcidZone", self.character, HazardTargetFaction.HostileOnly, 4, 6.0, 1)
end

function enemy:ChooseCard(character)
    return "적_점액 뿌리기"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character) }
end

return enemy
