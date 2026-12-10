local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage"))))
end

function card:Execute(info)
    local caster = info.caster
    if caster == nil or caster.isDead or info.targets == nil or info.targets.Count == 0 then return end
    local target = info.targets[0]
    if target == nil or target.isDead then return end

    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))

    local casterCoord = caster:GetGridPosition()
    local targetCoord = target:GetGridPosition()
    local dist = HexMath.Distance(casterCoord, targetCoord)
    if dist > 1 and GameMap.current ~= nil and caster.characterMove ~= nil then
        local dir = HexMath.DirectionFromCoords(casterCoord, targetCoord, caster.characterMove.facingDirection)
        local steps = math.min(3, dist - 1)
        local bestTile = nil
        for s = 1, steps do
            local tile = GameMap.current:GetTile(HexMath.Step(casterCoord, dir, s))
            if tile == nil or not tile:CanEnter(caster.characterMove) then break end
            bestTile = tile
        end
        if bestTile ~= nil then
            caster:DashToTile(bestTile)
        end
    end

    if caster.isDead or target.isDead then return end
    local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Charge))
    if not target.isDead then
        target:KnockbackFrom(caster, kb, result.finalDamageAmount)
    end
end

return card
