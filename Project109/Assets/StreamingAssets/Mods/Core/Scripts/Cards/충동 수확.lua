local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{maxConsume}", tostring(cardBase:GetFormattedValue("maxConsume")))
                    :gsub("{draw}", tostring(cardBase:GetFormattedValue("draw"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local maxConsume = math.floor(self.base:GetEffectiveValue("maxConsume"))
    local drawCount = math.floor(self.base:GetEffectiveValue("draw"))

    if cardInfo.targets ~= nil and cardInfo.targets.Count > 0 then
        local target = cardInfo.targets[0]
        if target ~= nil and not target.isDead then
            local consumed = target:ConsumeEffectStack("Bleeding", maxConsume)
            local frenzyGain = math.floor(consumed / 2)
            if frenzyGain > 0 then
                caster:TakeEffect(caster, "Frenzy", frenzyGain, 0)
            end
        end
    end

    local deck = caster.activeBattleDeck
    if deck == nil and RunManager.instance ~= nil and RunManager.instance.playerBattleController ~= nil then
        deck = RunManager.instance.playerBattleController.battleDeck
    end
    if deck ~= nil and drawCount > 0 then
        deck:DrawCards(drawCount)
    end
end

return card