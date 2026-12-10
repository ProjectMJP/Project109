local relic = {}

local MOD_MAX_STAM = "Relic_HeavyArmor_MaxStam"
local MOD_REGEN = "Relic_HeavyArmor_Regen"
local MOD_MOVE = "Relic_HeavyArmor_Move"

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    if owner ~= nil and owner.character ~= nil then
        local ch = owner.character
        ch:AddOrRefreshStatModifier(MOD_MAX_STAM, EventStructs.StatModifierTarget.MaxStamina, EventStructs.StatModifierOp.Flat, 20, EventStructs.StatModifierLifetime.Permanent, 0, false)
        ch:AddOrRefreshStatModifier(MOD_REGEN, EventStructs.StatModifierTarget.StaminaRegen, EventStructs.StatModifierOp.Percent, 0.15, EventStructs.StatModifierLifetime.Permanent, 0, false)
        ch:AddOrRefreshStatModifier(MOD_MOVE, EventStructs.StatModifierTarget.MoveRange, EventStructs.StatModifierOp.Flat, -1, EventStructs.StatModifierLifetime.Permanent, 0, false)
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    if targetOwner ~= nil and targetOwner.character ~= nil then
        local ch = targetOwner.character
        ch:RemoveStatModifier(MOD_MAX_STAM)
        ch:RemoveStatModifier(MOD_REGEN)
        ch:RemoveStatModifier(MOD_MOVE)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
