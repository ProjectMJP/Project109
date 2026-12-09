local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{dashDistance}", tostring(cardBase:GetFormattedValue("dashDistance")))
                    :gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{knockback}", tostring(cardBase:GetFormattedValue("knockback"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead or caster.characterMove == nil or GameMap.current == nil then return end
    local dashDist = math.floor(self.base:GetEffectiveValue("dashDistance"))
    local dmg = self.base:GetEffectiveValue("damage")
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    local facing = caster.characterMove.facingDirection

    local moved = caster:DashInDirection(facing, dashDist)
    if caster.isDead then return end

    -- 정지한 최종 위치(또는 돌진 목적지)의 정면 1칸 적 타격
    local stopCoord = HexMath.Step(caster:GetGridPosition(), facing, moved)
    -- MoveAlongPath는 비동기 코루틴이므로, 이동 직전 기준 예상 정지 위치의 정면 1칸 조회
    local frontCoord = HexMath.Step(stopCoord, facing, 1)
    local frontTile = GameMap.current:GetTile(frontCoord)
    if frontTile ~= nil and frontTile.occupyingCharacter ~= nil then
        local target = frontTile.occupyingCharacter
        if not target.isDead and caster:IsHostileTo(target) then
            local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Charge))
            if not target.isDead then
                target:KnockbackFrom(caster, kb, result.finalDamageAmount)
            end
        end
    end
end

return card