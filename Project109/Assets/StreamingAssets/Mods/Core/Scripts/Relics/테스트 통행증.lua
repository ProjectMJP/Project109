local relic = {}

local function resolveSourceId(self, relicBase)
    if self.sourceId ~= nil then return self.sourceId end
    if relicBase ~= nil and relicBase.ModifierSourceId ~= nil then
        return relicBase.ModifierSourceId
    end
    return "Relic_TestBypassPass"
end

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.sourceId = resolveSourceId(self, relicBase)
    if owner ~= nil and owner.playerStat ~= nil then
        owner.playerStat:AddBattleMapLockBypassSource(self.sourceId)
    end
end

function relic:OnRemoved(relicBase, owner)
    local targetOwner = owner or self.owner
    local sourceId = resolveSourceId(self, relicBase)
    if targetOwner ~= nil and targetOwner.playerStat ~= nil then
        targetOwner.playerStat:RemoveBattleMapLockBypassSource(sourceId)
    end
end

return relic
