-- Forge_Upgrade.lua
-- 고대의 대장간 - 카드 다회 수치 강화 (+1)

function CanSelect(dm)
    return dm:HasUpgradableCard()
end

function ExecuteChoice(dm)
    dm:OpenUpgradeCardUI()
    dm:MarkActiveInteractableUsed()
end

function GetDescription(dm)
    if not dm:HasUpgradableCard() then
        return "강화 가능한 카드가 없습니다."
    end
    return "보유 카드 1장을 강화(+1)합니다."
end
