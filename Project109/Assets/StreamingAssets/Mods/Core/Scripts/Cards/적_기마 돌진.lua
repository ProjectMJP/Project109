local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage"))))
end

function card:Execute(info)
    local caster = info.caster
    if caster == nil or caster.isDead or caster.characterMove == nil or GameMap.current == nil then return end
    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))

    local startCoord = caster:GetGridPosition()
    local dir = caster.characterMove.facingDirection
    if info.targets ~= nil and info.targets.Count > 0 and info.targets[0] ~= nil then
        dir = HexMath.DirectionFromCoords(startCoord, info.targets[0]:GetGridPosition(), dir)
        caster.characterMove:SetFacingDirection(dir, true)
    end

    local hitObstacle = false
    local lastWalkableTile = nil
    local hitTarget = nil

    for step = 1, 4 do
        local coord = HexMath.Step(startCoord, dir, step)
        if GameMap.current:IsWallOrOutside(coord.x, coord.y) then
            hitObstacle = true
            break
        end
        local tile = GameMap.current:GetTile(coord)
        if tile == nil or tile.isBlocked then
            hitObstacle = true
            break
        end
        if tile.occupyingCharacter ~= nil and not tile.occupyingCharacter.isDead and tile.occupyingCharacter ~= caster then
            if caster:IsHostileTo(tile.occupyingCharacter) then
                hitTarget = tile.occupyingCharacter
            end
            break
        end
        lastWalkableTile = tile
    end

    if lastWalkableTile ~= nil and not caster.isDead and not caster:IsRooted() and not caster:IsAnchored() then
        caster.characterMove:StepToTile(lastWalkableTile, EventStructs.MoveFlag.Normal, true, false)
        caster.transform.position = lastWalkableTile.transform.position
    end

    if hitTarget ~= nil and not hitTarget.isDead and not caster.isDead then
        local result = hitTarget:TakeDamage(EventStructs.DamageInfo(caster, hitTarget, dmg, EventStructs.DamageFlag.Charge))
        if not hitTarget.isDead then
            hitTarget:KnockbackFrom(caster, kb, result.finalDamageAmount)
        end
    end

    -- 경로에 벽/장애물/바위 기둥이 있어 충돌한 경우 자가 기절 2초 + 취약 3초
    if hitObstacle and not caster.isDead then
        caster:TakeEffect(caster, "Stun", 1, 2.0)
        caster:TakeEffect(caster, "Vulnerable", 1, 3.0)
    end
end

return card
