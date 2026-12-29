local card = {}

local DIRECTIONS = {
    LookDirection.East,
    LookDirection.NorthEast,
    LookDirection.NorthWest,
    LookDirection.West,
    LookDirection.SouthWest,
    LookDirection.SouthEast
}

local OPPOSITE_DIR = {
    [LookDirection.East] = LookDirection.West,
    [LookDirection.NorthEast] = LookDirection.SouthWest,
    [LookDirection.NorthWest] = LookDirection.SouthEast,
    [LookDirection.West] = LookDirection.East,
    [LookDirection.SouthWest] = LookDirection.NorthEast,
    [LookDirection.SouthEast] = LookDirection.NorthWest
}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{moveCostDiscount}", tostring(cardBase:GetFormattedValue("moveCostDiscount"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end

    local discount = math.max(1, math.floor(self.base:GetEffectiveValue("moveCostDiscount")))
    caster:AddOrRefreshStatModifier(
        "Card_FlankManeuver_MoveCost",
        StatTargets.GetId("MoveStaminaCost"),
        EventStructs.StatModifierOp.Flat,
        -discount,
        EventStructs.StatModifierLifetime.UntilTurnEnd,
        0,
        true
    )

    if cardInfo.targets == nil or cardInfo.targets.Count == 0 then return end
    local target = cardInfo.targets[0]
    if target == nil or target.isDead or GameMap.current == nil or caster.characterMove == nil or target.characterMove == nil then
        return
    end

    local casterTile = caster.characterMove:GetCurrentTile()
    local targetTile = target.characterMove:GetCurrentTile()
    if casterTile == nil or targetTile == nil then return end

    local casterCoord = casterTile:GetCoord()
    local targetCoord = targetTile:GetCoord()
    local targetFacing = target.characterMove.facingDirection
    local backDir = OPPOSITE_DIR[targetFacing] or LookDirection.West
    local backCoord = HexMath.Step(targetCoord, backDir, 1)

    local bestTile = nil
    local directBackTile = GameMap.current:GetDirectBackTile(target, caster)
    if directBackTile ~= nil and directBackTile ~= casterTile and HexMath.Distance(casterCoord, directBackTile:GetCoord()) <= 2 then
        bestTile = directBackTile
    else
        local bestBackDist = 999
        local bestCasterDist = 999
        for i = 1, #DIRECTIONS do
            local candCoord = HexMath.Step(targetCoord, DIRECTIONS[i], 1)
            local candTile = GameMap.current:GetTile(candCoord)
            if candTile ~= nil and candTile ~= casterTile and candTile:CanEnter(caster.characterMove) then
                local distFromCaster = HexMath.Distance(casterCoord, candCoord)
                if distFromCaster <= 2 then
                    local distToBack = HexMath.Distance(candCoord, backCoord)
                    if distToBack < bestBackDist or (distToBack == bestBackDist and distFromCaster < bestCasterDist) then
                        bestBackDist = distToBack
                        bestCasterDist = distFromCaster
                        bestTile = candTile
                    end
                end
            end
        end
    end

    if bestTile ~= nil then
        caster:DashToTile(bestTile, nil, function()
            if caster ~= nil and not caster.isDead and caster.characterMove ~= nil and target ~= nil and not target.isDead and target.characterMove ~= nil then
                local latestTargetTile = target.characterMove:GetCurrentTile()
                if latestTargetTile ~= nil then
                    caster.characterMove:LookAtTile(latestTargetTile)
                end
            end
        end)
    end
end

return card
