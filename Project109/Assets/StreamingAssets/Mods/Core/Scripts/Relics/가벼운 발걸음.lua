local relic = {}

local MOD_MAX_STAM = "Relic_LightFootstep_MaxStam"

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    if owner ~= nil and owner.character ~= nil then
        owner.character:AddOrRefreshStatModifier(MOD_MAX_STAM, EventStructs.StatModifierTarget.MaxStamina, EventStructs.StatModifierOp.Flat, -20, EventStructs.StatModifierLifetime.Permanent, 0, false)
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    if targetOwner ~= nil and targetOwner.character ~= nil then
        targetOwner.character:RemoveStatModifier(MOD_MAX_STAM)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
