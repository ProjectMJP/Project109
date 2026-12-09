local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.triggered = false
end

function relic:OnBattleStart()
    self.triggered = false
end

function relic:OnKill(info)
    if self.triggered then return end
    if self.owner == nil or self.owner.character == nil then return end
    if info == nil or info.caster ~= self.owner.character then return end

    self.triggered = true
    local ownerChar = self.owner.character
    ownerChar:TakeStamina(ownerChar, 30, EventStructs.StaminaFlag.OverStamina)
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
