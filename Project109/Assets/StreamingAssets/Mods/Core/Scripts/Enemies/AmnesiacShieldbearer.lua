local enemy = {}

function enemy:OnInit(character, controller)
    self.character = character
    self.controller = controller
    self.turnCount = 0
end

-- 패시브: 전방 3방향(FrontArc) 피격 피해 -30%
function enemy:OnBeforeTakeDamage(info)
    if info:IsFrontArc() then
        info.damageMultiplier = info.damageMultiplier * 0.7
    end
    return info
end

function enemy:ChooseCard(character)
    self.turnCount = (self.turnCount or 0) + 1
    if self.turnCount % 2 == 0 then
        return "적_진형 수호"
    end
    return "적_방패 밀어내기"
end

function enemy:Evaluate(character)
    return { cardId = self:ChooseCard(character) }
end

return enemy
