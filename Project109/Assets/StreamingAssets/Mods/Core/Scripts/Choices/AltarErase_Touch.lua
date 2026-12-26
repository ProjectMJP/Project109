-- AltarErase_Touch.lua
function CanSelect(dm)
    return dm:GetCardCount() > 0
end

function ExecuteChoice(dm)
    dm:OpenEraseCardUI(1)
    dm:MarkActiveInteractableUsed()
end

function GetDescription(dm)
    if dm:GetCardCount() == 0 then
        return "제거할 카드가 없습니다."
    end
    return "카드를 1 번 제거합니다."
end
