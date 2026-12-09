local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{knockback}", tostring(cardBase:GetFormattedValue("knockback")))
                    :gsub("{stunDuration}", tostring(cardBase:GetFormattedValue("stunDuration"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead or cardInfo.targets == nil or cardInfo.targets.Count == 0 then return end
    local target = cardInfo.targets[0]
    if target == nil or target.isDead then return end

    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    local stunDur = self.base:GetEffectiveValue("stunDuration")

    -- 거리 2 이상이면 대상 직전 인접 빈 타일까지 최대 2칸 돌진 (거리 1 인접 시전에서도 Charge 피해 발동)
    local casterCoord = caster:GetGridPosition()
    local targetCoord = target:GetGridPosition()
    local dist = HexMath.Distance(casterCoord, targetCoord)
    if dist > 1 and GameMap.current ~= nil then
        local dir = HexMath.DirectionFromCoords(casterCoord, targetCoord, caster.characterMove.facingDirection)
        local steps = math.min(2, dist - 1)
        local bestTile = nil
        for s = 1, steps do
            local coord = HexMath.Step(casterCoord, dir, s)
            local tile = GameMap.current:GetTile(coord)
            if tile == nil or not tile:CanEnter(caster.characterMove) then
                break
            end
            bestTile = tile
        end
        if bestTile ~= nil then
            caster:DashToTile(bestTile)
        end
    end

    if caster.isDead or target.isDead then return end
    local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Charge))
    if not target.isDead then
        local collided = target:KnockbackFrom(caster, kb, result.finalDamageAmount)
        if collided and not target.isDead then
            target:TakeEffect(caster, "Stun", 1, stunDur)
        end
    end
end

return card