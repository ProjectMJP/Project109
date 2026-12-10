local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.triggered = false
end

function relic:OnBattleStart()
    self.triggered = false
end

function relic:OnAfterTakeDamage(info)
    if self.triggered then return end
    if self.owner == nil or self.owner.character == nil then return end
    local ownerChar = self.owner.character
    if ownerChar.isDead then return end
    if info == nil or info.target ~= ownerChar or info.caster ~= ownerChar then return end
    if info.hpDamageAmount <= 0 and info.finalDamageAmount <= 0 then return end

    self.triggered = true
    if ownerChar.activeBattleDeck ~= nil then
        ownerChar.activeBattleDeck:DrawCards(1)
    end
    ownerChar:TakeStamina(ownerChar, 20, EventStructs.StaminaFlag.OverStamina)
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
