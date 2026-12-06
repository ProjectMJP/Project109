local card = {}
function card:OnInit(cardBase, owner)
    self.base = cardBase
    self.cardsPlayedThisTurn = 0
end
function card:OnTurnStart()
    self.cardsPlayedThisTurn = 0
end
function card:OnAfterUseCard(cardInfo)
    if cardInfo.caster == self.base.owner then
        self.cardsPlayedThisTurn = (self.cardsPlayedThisTurn or 0) + 1
    end
end
function card:GetDescription(cardBase, template)
    local baseDamage = cardBase:GetFormattedValue("damage")
    local bonus = cardBase:GetFormattedValue("bonus")
    return (template:gsub("{damage}", tostring(baseDamage)):gsub("{bonus}", tostring(bonus)))
end
function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if cardInfo.targets ~= nil and cardInfo.targets.Count > 0 then
        local baseDamage = self.base:GetEffectiveValue("damage")
        local bonus = self.base:GetEffectiveValue("bonus")
        local playedCount = self.cardsPlayedThisTurn or 0
        local totalDamage = baseDamage + (playedCount * bonus)
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            local dmgInfo = EventStructs.DamageInfo(caster, target, totalDamage, EventStructs.DamageFlag.Normal)
            target:TakeDamage(dmgInfo)
        end
    end
end
return card