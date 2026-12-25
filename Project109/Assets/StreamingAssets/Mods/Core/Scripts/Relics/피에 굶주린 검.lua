local relic = {}

local function resolveSourceId(self, relicBase)
    if self.sourceId ~= nil then return self.sourceId end
    if relicBase ~= nil and relicBase.ModifierSourceId ~= nil then
        return relicBase.ModifierSourceId
    end
    return "Relic_BloodthirstySword"
end

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.sourceId = resolveSourceId(self, relicBase)
    if owner ~= nil and owner.character ~= nil then
        owner.character:SetFrenzyConsumeNextAttackBonus(self.sourceId, 6)
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    local sourceId = resolveSourceId(self, relicBase)
    if targetOwner ~= nil and targetOwner.character ~= nil then
        targetOwner.character:RemoveFrenzyConsumeNextAttackBonus(sourceId)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
