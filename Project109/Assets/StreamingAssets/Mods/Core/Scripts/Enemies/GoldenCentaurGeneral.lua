local enemy = {}

local PHASE1_PATTERN = {
    "적_기마 돌진",
    "적_황금 창 찌르기",
    "적_황금 진영"
}

local PHASE2_PATTERN = {
    "적_유성창 투척",
    "적_폭주 회전 베기",
    "적_강화 기마 돌진"
}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.phase = 1
    self.stepIndex = 0
end

-- HP 50% 이하 생존 시 배리어 직후 최우선 인터럽트로 2페이즈 전환 (강제 컷 없음)
function enemy:OnPhaseChange(character, newPhase)
    self.phase = newPhase or 2
    self.stepIndex = 0

    if GameMap.current ~= nil then
        -- 맵 내부 장애물/기둥 일괄 파괴 및 외곽 테두리 지속 화염/망각 장판 생성
        GameMap.current:DestroyAllInteriorObstacles()
        GameMap.current:SpawnPerimeterZones("OblivionFireZone", character, 8, -1)
    end
end

function enemy:OnCardExecuted(character, cardId)
    self.stepIndex = (self.stepIndex or 0) + 1
end

function enemy:Evaluate(character)
    local pattern = (self.phase >= 2) and PHASE2_PATTERN or PHASE1_PATTERN
    local idx = ((self.stepIndex or 0) % #pattern) + 1
    local cardId = pattern[idx]
    local advanceBeforeCast = false
    if self.phase < 2 and cardId == "적_황금 진영" then
        local dist = self.controller ~= nil and self.controller:GetDistanceToPriorityHostile() or 99
        advanceBeforeCast = (dist > 4)
    end
    return { cardId = cardId, advanceBeforeCast = advanceBeforeCast }
end

function enemy:ChooseCard(character)
    return self:Evaluate(character).cardId
end

return enemy
