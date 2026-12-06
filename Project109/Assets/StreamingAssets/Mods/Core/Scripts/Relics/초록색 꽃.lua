local relic = {}

function relic:OnInit(relicBase, owner)
    self.base  = relicBase
    self.owner = owner
end

function relic:OnBeforeTakeHeal(info)
    if info.target ~= self.owner.character then return info end
    info.baseHealAmount = info.baseHealAmount * 1.3
    return info
end

return relic
