local relic = {}

local function syncLowHpStrength(self)
    if self.owner == nil or self.owner.character == nil then return end
    local ownerChar = self.owner.character
    if ownerChar.isDead or ownerChar.maxHealth <= 0 then return end

    local isLowHp = ownerChar.curHealth <= (ownerChar.maxHealth * 0.5)
    if isLowHp and not self.isBonusActive then
        self.isBonusActive = true
        ownerChar:TakeEffect(ownerChar, "Strength", 3, 999)
    elseif not isLowHp and self.isBonusActive then
        self.isBonusActive = false
        ownerChar:ConsumeEffectStack("Strength", 3)
    end
end

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.isBonusActive = false
end

function relic:OnBattleStart()
    self.isBonusActive = false
    syncLowHpStrength(self)
end

function relic:OnAfterTakeDamage(info)
    syncLowHpStrength(self)
end

function relic:OnAfterTakeHeal(info)
    syncLowHpStrength(self)
end

function relic:OnBattleEnd()
    self.isBonusActive = false
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
