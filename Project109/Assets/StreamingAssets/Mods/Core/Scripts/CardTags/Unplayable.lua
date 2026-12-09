-- Unplayable.lua
local Unplayable = DefineCardTag("Unplayable")

function Unplayable:OnInit(tagBase, card)
    self.base = tagBase
    self.card = card
end

function Unplayable:GetDisplayName()
    return "사용 불가"
end

function Unplayable:GetDescription()
    return "직접 시전할 수 없는 카드입니다."
end

function Unplayable:OnRemoved()
end

return Unplayable
