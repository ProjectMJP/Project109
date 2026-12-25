local relic = {}

local function resolveSourceId(self, relicBase)
    if self.sourceId ~= nil then return self.sourceId end
    if relicBase ~= nil and relicBase.ModifierSourceId ~= nil then
        return relicBase.ModifierSourceId
    end
    return "Relic_LightFootstep"
end

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.sourceId = resolveSourceId(self, relicBase)
    if owner ~= nil and owner.character ~= nil then
        owner.character:AddOrRefreshStatModifier(self.sourceId .. "_MaxStam", EventStructs.StatModifierTarget.MaxStamina, EventStructs.StatModifierOp.Flat, -20, EventStructs.StatModifierLifetime.Permanent, 0, false)
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    local sourceId = resolveSourceId(self, relicBase)
    if targetOwner ~= nil and targetOwner.character ~= nil then
        targetOwner.character:RemoveStatModifier(sourceId .. "_MaxStam")
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
