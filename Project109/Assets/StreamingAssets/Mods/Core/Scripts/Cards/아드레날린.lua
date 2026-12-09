local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{duration}", tostring(cardBase:GetFormattedValue("duration")))
                    :gsub("{draw}", tostring(cardBase:GetFormattedValue("draw"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local dur = self.base:GetEffectiveValue("duration")
    local draw = math.floor(self.base:GetEffectiveValue("draw"))

    caster:TakeEffect(caster, "Adrenaline", 1, dur)
    local deck = caster.activeBattleDeck
    if deck == nil and RunManager.instance ~= nil and RunManager.instance.playerBattleController ~= nil then
        deck = RunManager.instance.playerBattleController.battleDeck
    end
    if deck ~= nil and draw > 0 then
        deck:DrawCards(draw)
    end
end

return card