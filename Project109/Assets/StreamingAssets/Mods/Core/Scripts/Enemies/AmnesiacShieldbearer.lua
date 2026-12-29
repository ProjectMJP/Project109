local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.executedCount = 0
end

function enemy:OnCardExecuted(character, cardId)
    self.executedCount = (self.executedCount or 0) + 1
end

-- 패시브: 전방 3방향(FrontArc) 피격 피해 -30%
function enemy:OnBeforeTakeDamage(info)
    if info:IsFrontArc() then
        info.damageMultiplier = info.damageMultiplier * 0.7
    end
    return info
end

function enemy:Evaluate(character)
    local dist = self.controller ~= nil and self.controller:GetDistanceToPriorityHostile() or 99
    if (self.executedCount or 0) % 2 == 1 then
        if dist <= 3 then
            return { cardId = "적_진형 수호", advanceBeforeCast = false }
        elseif dist <= 5 then
            return { cardId = "적_진형 수호", advanceBeforeCast = true }
        end
        return { cardId = "적_방패 밀어내기", advanceBeforeCast = false }
    end
    return { cardId = "적_방패 밀어내기", advanceBeforeCast = false }
end

function enemy:ChooseCard(character)
    return self:Evaluate(character).cardId
end

return enemy
