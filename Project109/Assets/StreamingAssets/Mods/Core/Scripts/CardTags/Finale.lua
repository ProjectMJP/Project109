-- Finale.lua
local Finale = DefineCardTag("Finale")

function Finale:OnInit(tagBase, card)
    self.base = tagBase
    self.card = card
end

function Finale:GetDisplayName()
    return "피날레"
end

function Finale:GetDescription()
    return "사용 완료 즉시 현재 턴을 종료합니다."
end

function Finale:OnRemoved()
end

return Finale
