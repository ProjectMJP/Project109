-- MysteryTombstone_Pray.lua
function CanSelect(dm)
    return dm:GetGold() >= 50
end

function ExecuteChoice(dm)
    dm:ConsumeGold(50)
    dm:AddCard("관통 분쇄")
    dm:MarkActiveInteractableUsed()
end

function GetDescription(dm)
    return "<color=red>50 소모</color>, 관통 분쇄를 획득합니다."
end
