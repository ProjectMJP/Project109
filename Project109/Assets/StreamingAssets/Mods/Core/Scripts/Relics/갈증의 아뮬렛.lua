local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnKill(info)
    if self.owner == nil or self.owner.character == nil then return end
    local ownerChar = self.owner.character
    if ownerChar.isDead then return end
    if info == nil or info.caster ~= ownerChar or info.target == nil then return end

    if info.target:GetEffectStack("Bleeding") > 0 then
        ownerChar:TakeHeal(ownerChar, 3)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
