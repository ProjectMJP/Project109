local relic = {}

local MOD_MAX_STAM = "Relic_HeavyCrown_MaxStam"
local MOD_REGEN = "Relic_HeavyCrown_Regen"

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    if owner ~= nil then
        if owner.character ~= nil then
            local ch = owner.character
            ch:AddOrRefreshStatModifier(MOD_MAX_STAM, EventStructs.StatModifierTarget.MaxStamina, EventStructs.StatModifierOp.Flat, 40, EventStructs.StatModifierLifetime.Permanent, 0, false)
            ch:AddOrRefreshStatModifier(MOD_REGEN, EventStructs.StatModifierTarget.StaminaRegen, EventStructs.StatModifierOp.Percent, -0.15, EventStructs.StatModifierLifetime.Permanent, 0, false)
        end
        if owner.playerStat ~= nil then
            owner.playerStat.BaseDrawCount = owner.playerStat.BaseDrawCount + 1
        end
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    if targetOwner ~= nil then
        if targetOwner.character ~= nil then
            local ch = targetOwner.character
            ch:RemoveStatModifier(MOD_MAX_STAM)
            ch:RemoveStatModifier(MOD_REGEN)
        end
        if targetOwner.playerStat ~= nil then
            targetOwner.playerStat.BaseDrawCount = math.max(1, targetOwner.playerStat.BaseDrawCount - 1)
        end
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
