local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield"))))
end

function card:Execute(info)
    local caster = info.caster
    if caster == nil or caster.isDead then return end
    local shield = self.base:GetEffectiveValue("shield")
    caster:TakeEffect(caster, "Strength", 2, 999)
    caster:TakeShield(caster, shield)
    caster:AddOrRefreshStatModifier(
        "Enemy_BattleRoar_Move",
        EventStructs.StatModifierTarget.MoveRange,
        EventStructs.StatModifierOp.Flat,
        1,
        EventStructs.StatModifierLifetime.TurnCount,
        2,
        true
    )
end

return card
