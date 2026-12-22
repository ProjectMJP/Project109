-- Large.lua
-- 대형 유닛 태그: 부착/초기화 시 상시 버프 "Immovable"(부동)을 자동 부여합니다.
local Large = DefineUnitTag("Large")

function Large:OnInit(tagBase, character)
    self.base = tagBase
    self.character = character

    if character ~= nil and not character.isDead then
        if character.effectManager == nil or not character.effectManager:HasEffect("Immovable") then
            character:TakeEffect(character, "Immovable", 1, 0)
        end
    end
end

function Large:GetDisplayName()
    return "대형"
end

function Large:GetDescription()
    return "강제 이동(넉백)에 면역(부동)입니다. 밀려나지 않는 대신 제자리에서 벽 충돌 피해를 받습니다."
end

return Large
