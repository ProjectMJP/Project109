-- AltarGold_TakeGold.lua
function CanSelect(dm)
    return true
end

function ExecuteChoice(dm)
    dm:AddGold(300)
    dm:AddCard("찬탈자의 탐욕")
    dm:MarkActiveInteractableUsed()
end

function GetDescription(dm)
    return "재화를 300 획득합니다. 저주 '찬탈자의 탐욕'을 얻습니다."
end
