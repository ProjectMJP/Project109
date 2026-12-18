local effect = {}

local MODIFIER_SOURCE_ID = "Effect_Juggernaut_MoveLock"

function effect:OnInit(effectBase)
    self.base = effectBase
end

function effect:OnAdded(effectInstance, caster, target, stack, duration)
    if target ~= nil then
        target:AddOrRefreshStatModifier(
            MODIFIER_SOURCE_ID,
            EventStructs.StatModifierTarget.MoveRange,
            EventStructs.StatModifierOp.Percent,
            -1,
            EventStructs.StatModifierLifetime.Permanent,
            0,
            true
        )
        target.curMoveRange = 0
        target.isJuggernautActive = true
    end
end

function effect:OnAfterUseCard(cardInfo)
    local target = self.base.target
    if target == nil or target.isDead then return end

    if cardInfo.caster == target and cardInfo.card ~= nil and cardInfo.card.cardData ~= nil and cardInfo.card.cardData.cardType == "Attack" then
        -- 캐릭터의 6방향 시선(LookDirection) 조회
        local look = LookDirection.East
        if target.characterMove ~= nil then
            look = target.characterMove.facingDirection
        end

        -- 끝단 우선 정렬: 앞의 타깃을 직전 카드 총 피해 합계 기준으로 먼저 1칸 밀쳐낸 뒤 시전자가 대시 전진
        if cardInfo.targets ~= nil and cardInfo.targets.Count > 0 then
            local enemy = cardInfo.targets[0]
            if enemy ~= nil and not enemy.isDead then
                enemy:KnockbackFrom(target, 1, target.lastCardTotalDamage)
            end
        end

        -- 전방 1칸 대시 전진 (MoveFlag.Dash)
        if not target.isDead then
            target:DashInDirection(look, 1)
        end
    end
end

function effect:OnRemoved()
    if self.base ~= nil and self.base.target ~= nil then
        self.base.target:RemoveStatModifier(MODIFIER_SOURCE_ID)
        self.base.target.isJuggernautActive = false
    end
end

function effect:OnTurnEnd()
    if self.base ~= nil and self.base.target ~= nil and self.base.target.effectManager ~= nil then
        self.base.target.effectManager:RemoveEffect(self.base)
    end
end

function effect:GetDescription(effectBase, template)
    return template
end

return effect

