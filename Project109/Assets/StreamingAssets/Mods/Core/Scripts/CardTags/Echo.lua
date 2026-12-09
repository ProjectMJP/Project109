-- Echo.lua
local Echo = DefineCardTag("Echo")

function Echo:OnInit(tagBase, card)
    self.base = tagBase
    self.card = card
end

function Echo:GetDisplayName()
    return "메아리"
end

function Echo:GetDescription()
    return "사용 시 이번 턴에만 쓸 수 있는 휘발 복사본 1장을 손패에 생성합니다."
end

function Echo:OnRemoved()
end

return Echo
