-- SuspiciousDoor_Light.lua
function CanSelect(dm)
    return dm:HasUpgradableCard()
end

function ExecuteChoice(dm)
    dm:OpenUpgradeCardUI(false)
    dm:MarkActiveInteractableUsed()
end

function GetDescription(dm)
    if not dm:HasUpgradableCard() then
        return "강화 가능한 카드가 없습니다."
    end
    return "미강화 카드 1장을 1회 분기 강화합니다."
end
