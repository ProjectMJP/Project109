local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{knockback}", tostring(cardBase:GetFormattedValue("knockback")))
                    :gsub("{draw}", tostring(cardBase:GetFormattedValue("draw")))
                    :gsub("{stamina}", tostring(cardBase:GetFormattedValue("stamina"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or cardInfo.targets == nil then return end
    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    local drawPerKill = math.floor(self.base:GetEffectiveValue("draw"))
    local stamPerKill = self.base:GetEffectiveValue("stamina")
    local casterCoord = caster:GetGridPosition()

    local sorted = {}
    for i = 0, cardInfo.targets.Count - 1 do
        local t = cardInfo.targets[i]
        if t ~= nil and not t.isDead then
            sorted[#sorted + 1] = t
        end
    end
    table.sort(sorted, function(a, b)
        return HexMath.Distance(casterCoord, a:GetGridPosition()) > HexMath.Distance(casterCoord, b:GetGridPosition())
    end)

    local collisionKills = 0
    for _, target in ipairs(sorted) do
        if not target.isDead then
            local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal))
            if not result.isFatal then
                if target.isDead then
                    -- 충격 역류 등 즉시 연쇄 벽 충돌로 처치된 경우
                    collisionKills = collisionKills + 1
                else
                    local collided = target:KnockbackFrom(caster, kb, result.finalDamageAmount)
                    if collided and target.isDead then
                        collisionKills = collisionKills + 1
                    end
                end
            end
        end
    end

    if collisionKills > 0 and not caster.isDead then
        caster:TakeStamina(caster, stamPerKill * collisionKills, EventStructs.StaminaFlag.OverStamina)
        local deck = caster.activeBattleDeck
        if deck == nil and RunManager.instance ~= nil and RunManager.instance.playerBattleController ~= nil then
            deck = RunManager.instance.playerBattleController.battleDeck
        end
        if deck ~= nil then
            deck:DrawCards(drawPerKill * collisionKills)
        end
    end
end

return card