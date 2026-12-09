local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{draw}", tostring(cardBase:GetFormattedValue("draw")))
                    :gsub("{shield}", tostring(cardBase:GetFormattedValue("shield"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local draw = math.floor(self.base:GetEffectiveValue("draw"))
    local shield = self.base:GetEffectiveValue("shield")

    local deck = caster.activeBattleDeck
    if deck == nil and RunManager.instance ~= nil and RunManager.instance.playerBattleController ~= nil then
        deck = RunManager.instance.playerBattleController.battleDeck
    end
    if deck ~= nil and draw > 0 then
        deck:DrawCards(draw)
    end
    caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
end

return card