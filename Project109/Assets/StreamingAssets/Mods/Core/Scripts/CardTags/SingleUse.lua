-- SingleUse.lua
local SingleUse = DefineCardTag("SingleUse")

function SingleUse:OnInit(tagBase, card)
    self.base = tagBase
    self.card = card
end

function SingleUse:GetDisplayName()
    return "일회성"
end

function SingleUse:GetDescription()
    return "사용 시 마스터 덱에서 영구히 제거됩니다."
end

function SingleUse:OnRemoved()
end

return SingleUse
