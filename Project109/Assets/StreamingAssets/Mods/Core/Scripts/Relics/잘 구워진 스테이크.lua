local relic = {}

local MODIFIER_SOURCE_ID = "Relic_WellDoneSteak"

function relic:OnInit(relicBase, owner)
    self.base  = relicBase
    self.owner = owner
    local character = owner.character
    if character ~= nil and character.curCharacterStat ~= nil then
        character:AddOrRefreshStatModifier(
            MODIFIER_SOURCE_ID,
            EventStructs.StatModifierTarget.MaxHealth,
            EventStructs.StatModifierOp.Flat,
            20,
            EventStructs.StatModifierLifetime.Permanent,
            0,
            false
        )
        if relicBase == nil or not relicBase.IsRestoredFromSave then
            character.curHealth = math.min(character.curHealth + 20, character.curCharacterStat.maxHealth)
        end
    end
end

function relic:OnRemoved(relicBase, owner)
    local character = owner.character
    if character ~= nil then
        character:RemoveStatModifier(MODIFIER_SOURCE_ID)
    end
end

return relic
