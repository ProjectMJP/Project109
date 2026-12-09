local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{knockback}", tostring(cardBase:GetFormattedValue("knockback")))
                    :gsub("{pillarHp}", tostring(cardBase:GetFormattedValue("pillarHp")))
                    :gsub("{pillarCount}", tostring(cardBase:GetFormattedValue("pillarCount"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil then return end
    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    local pillarHp = self.base:GetEffectiveValue("pillarHp")
    local maxPillars = math.floor(self.base:GetEffectiveValue("pillarCount"))
    local casterCoord = caster:GetGridPosition()

    if cardInfo.targets ~= nil then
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

        for _, target in ipairs(sorted) do
            if not target.isDead then
                local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal))
                if not target.isDead then
                    target:KnockbackFrom(caster, kb, result.finalDamageAmount)
                end
            end
        end
    end

    -- 외곽(거리 2) 빈 타일에 바위 기둥(HP 20) 최대 3개 생성
    if GameMap.current ~= nil and caster.characterMove ~= nil then
        local facing = caster.characterMove.facingDirection
        local aoeCoords = GameMap.current:CalculateCardAoECoords(casterCoord, cardInfo.targetPosition, self.base, facing)
        local spawned = 0
        if aoeCoords ~= nil then
            for i = 0, aoeCoords.Count - 1 do
                if spawned >= maxPillars then break end
                local coord = aoeCoords[i]
                if HexMath.Distance(casterCoord, coord) == 2 then
                    local pillar = GameMap.current:SpawnDestructibleObstacle(coord, pillarHp, "Obstacle_RockPillar", "RockPillar")
                    if pillar ~= nil then
                        spawned = spawned + 1
                    end
                end
            end
        end
    end
end

return card