local relic = {}

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
    self.turnKills = 0
    self.triggeredThisTurn = false
end

function relic:OnBattleStart()
    self.turnKills = 0
    self.triggeredThisTurn = false
end

function relic:OnTurnStart()
    self.turnKills = 0
    self.triggeredThisTurn = false
end

function relic:OnKill(info)
    if self.triggeredThisTurn then return end
    if self.owner == nil or self.owner.character == nil then return end
    local ownerChar = self.owner.character
    if ownerChar.isDead then return end
    if info == nil or info.caster ~= ownerChar or info.target == nil or info.target == ownerChar then return end

    self.turnKills = self.turnKills + 1
    if self.turnKills >= 2 then
        self.triggeredThisTurn = true
        if ownerChar.activeBattleDeck ~= nil then
            ownerChar.activeBattleDeck:DrawCards(1)
        end
        ownerChar:TakeStamina(ownerChar, 30, EventStructs.StaminaFlag.OverStamina)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
