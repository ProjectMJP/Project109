local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{moveCostDiscount}", tostring(cardBase:GetFormattedValue("moveCostDiscount")))
                    :gsub("{draw}", tostring(cardBase:GetFormattedValue("draw"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end

    local discount = math.max(1, math.floor(self.base:GetEffectiveValue("moveCostDiscount")))
    local draw = math.floor(self.base:GetEffectiveValue("draw"))

    caster:AddOrRefreshStatModifier(
        "Card_LightMarch_MoveCost",
        StatTargets.GetId("MoveStaminaCost"),
        EventStructs.StatModifierOp.Flat,
        -discount,
        EventStructs.StatModifierLifetime.UntilTurnEnd,
        0,
        true
    )

    local deck = caster.activeBattleDeck
    if deck == nil and RunManager.instance ~= nil and RunManager.instance.playerBattleController ~= nil then
        deck = RunManager.instance.playerBattleController.battleDeck
    end
    if deck ~= nil and draw > 0 then
        deck:DrawCards(draw)
    end
end

return card
