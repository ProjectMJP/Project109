-- AltarUpgrade_Touch.lua
-- 특수 제단 - 희귀/특수 분기 확정 1회 분기 강화
function CanSelect(dm)
    return dm:HasUpgradableCard()
end

function ExecuteChoice(dm)
    dm:OpenUpgradeCardUI(true)
    dm:MarkActiveInteractableUsed()
end

function GetDescription(dm)
    if not dm:HasUpgradableCard() then
        return "강화 가능한 카드가 없습니다."
    end
    return "희귀·특수 분기가 보장되는 1회 분기 강화를 진행합니다."
end
