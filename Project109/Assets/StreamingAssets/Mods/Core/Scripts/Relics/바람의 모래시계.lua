local relic = {}

local MOD_SOURCE_ID = "Relic_WindHourglass"

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    if owner ~= nil and owner.character ~= nil then
        owner.character:AddOrRefreshStatModifier(
            MOD_SOURCE_ID,
            EventStructs.StatModifierTarget.StaminaRegen,
            EventStructs.StatModifierOp.Percent,
            0.15,
            EventStructs.StatModifierLifetime.Permanent,
            0,
            false
        )
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    if targetOwner ~= nil and targetOwner.character ~= nil then
        targetOwner.character:RemoveStatModifier(MOD_SOURCE_ID)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
