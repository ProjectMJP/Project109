local relic = {}

local DIRECTIONS = {
    LookDirection.East,
    LookDirection.NorthEast,
    LookDirection.NorthWest,
    LookDirection.West,
    LookDirection.SouthWest,
    LookDirection.SouthEast
}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnAfterCollision(info)
    if self.owner == nil or self.owner.character == nil then return end
    local ownerChar = self.owner.character
    if ownerChar.isDead or GameMap.current == nil then return end
    if info == nil or info.caster ~= ownerChar or info.target == nil then return end

    local splash = math.floor((info.finalDamageAmount * 0.3) + 0.5)
    if splash <= 0 then return end

    local originCoord = info.target:GetGridPosition()
    for i = 1, #DIRECTIONS do
        local neighborCoord = HexMath.Step(originCoord, DIRECTIONS[i], 1)
        local tile = GameMap.current:GetTile(neighborCoord)
        if tile ~= nil and tile.occupyingCharacter ~= nil then
            local other = tile.occupyingCharacter
            if other ~= info.target and not other.isDead and ownerChar:IsHostileTo(other) then
                local splashInfo = EventStructs.DamageInfo(ownerChar, other, splash, EventStructs.DamageFlag.Normal)
                splashInfo:SetOriginCoord(originCoord)
                other:TakeDamage(splashInfo)
            end
        end
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
