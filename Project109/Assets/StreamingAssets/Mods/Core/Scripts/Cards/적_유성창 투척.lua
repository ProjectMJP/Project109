local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
    self.markedCoords = nil
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage"))))
end

local function findPlayerCharacter()
    if RunManager.instance ~= nil and RunManager.instance.battleManager ~= nil then
        local players = RunManager.instance.battleManager.PlayerTeam
        if players ~= nil and players.Count > 0 and players[0] ~= nil then
            return players[0].controlledCharacter
        end
    end
    return nil
end

function card:Execute(info)
    local caster = info.caster
    if caster == nil or caster.isDead or GameMap.current == nil then return end
    local dmg = self.base:GetEffectiveValue("damage")

    -- 1. 이전 표식 타일(또는 최초 시전 시 선정된 타일)에 유성창 착탄: 18딜 + 지속 화염 장판
    local impactCoords = self.markedCoords
    if impactCoords == nil or #impactCoords == 0 then
        impactCoords = {}
        local tiles = GameMap.current:PickRandomWalkableTiles(3)
        if tiles ~= nil then
            for i = 0, tiles.Count - 1 do
                if tiles[i] ~= nil then
                    impactCoords[#impactCoords + 1] = tiles[i]:GetCoord()
                end
            end
        end
    end

    for i = 1, #impactCoords do
        local coord = impactCoords[i]
        local tile = GameMap.current:GetTile(coord)
        if tile ~= nil then
            if tile.occupyingCharacter ~= nil and not tile.occupyingCharacter.isDead and caster:IsHostileTo(tile.occupyingCharacter) then
                local dmgInfo = EventStructs.DamageInfo(caster, tile.occupyingCharacter, dmg, EventStructs.DamageFlag.Normal)
                dmgInfo:SetOriginCoord(coord)
                tile.occupyingCharacter:TakeDamage(dmgInfo)
            end
            GameMap.current:SpawnTimedZone(coord, "OblivionFireZone", caster, HazardTargetFaction.HostileOnly, 8, -1)
        end
    end

    -- 플레이어 버림 더미에 방해 카드 '화상' 1장 추가
    local playerChar = findPlayerCharacter()
    if playerChar ~= nil and not playerChar.isDead then
        playerChar:AddTemporaryCardToDiscardPile("화상", 1)
    end

    -- 2. 다음 턴 착탄할 무작위 3개 타일 표식 예약
    self.markedCoords = {}
    local nextTiles = GameMap.current:PickRandomWalkableTiles(3)
    if nextTiles ~= nil then
        for i = 0, nextTiles.Count - 1 do
            if nextTiles[i] ~= nil then
                self.markedCoords[#self.markedCoords + 1] = nextTiles[i]:GetCoord()
            end
        end
    end
end

return card
