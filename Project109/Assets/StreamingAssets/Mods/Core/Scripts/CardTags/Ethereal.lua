-- Ethereal.lua
local Ethereal = DefineCardTag("Ethereal")

function Ethereal:OnInit(tagBase, card)
    self.base = tagBase
    self.card = card
end

function Ethereal:GetDisplayName()
    return "휘발"
end

function Ethereal:GetDescription()
    return "턴 종료 시 손패에 남아있으면 자동으로 소멸합니다."
end

function Ethereal:OnRemoved()
end

return Ethereal
