local relic = {}

local function resolveSourceId(self, relicBase)
    if self.sourceId ~= nil then return self.sourceId end
    if relicBase ~= nil and relicBase.ModifierSourceId ~= nil then
        return relicBase.ModifierSourceId
    end
    return "Relic_HeavyCrown"
end

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.sourceId = resolveSourceId(self, relicBase)
    local modMaxStam = self.sourceId .. "_MaxStam"
    local modRegen = self.sourceId .. "_Regen"
    if owner ~= nil then
        if owner.character ~= nil then
            local ch = owner.character
            ch:AddOrRefreshStatModifier(modMaxStam, EventStructs.StatModifierTarget.MaxStamina, EventStructs.StatModifierOp.Flat, 40, EventStructs.StatModifierLifetime.Permanent, 0, false)
            ch:AddOrRefreshStatModifier(modRegen, EventStructs.StatModifierTarget.StaminaRegen, EventStructs.StatModifierOp.Percent, -0.15, EventStructs.StatModifierLifetime.Permanent, 0, false)
        end
        if owner.playerStat ~= nil then
            owner.playerStat:SetBaseDrawCountModifier(self.sourceId, 1)
        end
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    local sourceId = resolveSourceId(self, relicBase)
    if targetOwner ~= nil then
        if targetOwner.character ~= nil then
            local ch = targetOwner.character
            ch:RemoveStatModifier(sourceId .. "_MaxStam")
            ch:RemoveStatModifier(sourceId .. "_Regen")
        end
        if targetOwner.playerStat ~= nil then
            targetOwner.playerStat:RemoveBaseDrawCountModifier(sourceId)
        end
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
