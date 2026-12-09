local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return template
end

function card:OnCalculateTurnEndStamina(info)
    if self.base == nil or info.character == nil then return info end
    local deck = info.character.activeBattleDeck
    if deck ~= nil and deck:IsCardInHand(self.base) then
        info.carryOverRatio = 0
    end
    return info
end

function card:Execute(cardInfo)
end

return card
