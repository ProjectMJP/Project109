-- Exhaust.lua
local Exhaust = DefineCardTag("Exhaust")

function Exhaust:OnInit(tagBase, card)
    self.base = tagBase
    self.card = card
end

function Exhaust:GetDisplayName()
    return "소멸"
end

function Exhaust:GetDescription()
    return "사용 후 이번 전투 동안 소멸 더미로 이동합니다."
end

function Exhaust:OnRemoved()
end

return Exhaust
