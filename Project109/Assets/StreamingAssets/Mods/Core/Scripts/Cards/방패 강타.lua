local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shieldRatio}", tostring(cardBase:GetFormattedValue("shieldRatio")))
                    :gsub("{knockback}", tostring(cardBase:GetFormattedValue("knockback"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or cardInfo.targets == nil then return end
    local ratio = self.base:GetEffectiveValue("shieldRatio") * 0.01
    local kb = math.floor(self.base:GetEffectiveValue("knockback"))
    local dmg = UnityEngine.Mathf.RoundToInt(caster.shield * ratio)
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

    for _, target in ipairs(sorted) do
        if not target.isDead then
            local result = target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal))
            if not target.isDead then
                target:KnockbackFrom(caster, kb, result.finalDamageAmount)
            end
        end
    end
end

return card