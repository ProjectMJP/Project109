local relic = {}

local function resolveSourceId(self, relicBase)
    if self.sourceId ~= nil then return self.sourceId end
    if relicBase ~= nil and relicBase.ModifierSourceId ~= nil then
        return relicBase.ModifierSourceId
    end
    return "Relic_HeavyArmor"
end

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.sourceId = resolveSourceId(self, relicBase)
    if owner ~= nil and owner.character ~= nil then
        local ch = owner.character
        ch:AddOrRefreshStatModifier(self.sourceId .. "_MaxStam", EventStructs.StatModifierTarget.MaxStamina, EventStructs.StatModifierOp.Flat, 20, EventStructs.StatModifierLifetime.Permanent, 0, false)
        ch:AddOrRefreshStatModifier(self.sourceId .. "_Regen", EventStructs.StatModifierTarget.StaminaRegen, EventStructs.StatModifierOp.Percent, 0.15, EventStructs.StatModifierLifetime.Permanent, 0, false)
        ch:AddOrRefreshStatModifier(self.sourceId .. "_Move", EventStructs.StatModifierTarget.MoveRange, EventStructs.StatModifierOp.Flat, -1, EventStructs.StatModifierLifetime.Permanent, 0, false)
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    local sourceId = resolveSourceId(self, relicBase)
    if targetOwner ~= nil and targetOwner.character ~= nil then
        local ch = targetOwner.character
        ch:RemoveStatModifier(sourceId .. "_MaxStam")
        ch:RemoveStatModifier(sourceId .. "_Regen")
        ch:RemoveStatModifier(sourceId .. "_Move")
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
