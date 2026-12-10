local relic = {}

local MOD_SOURCE_ID = "Relic_SerratedBlade"

local function applyBleedExtension(target)
    if target == nil or target.isDead then return end
    target:AddOrRefreshEffectDurationRateModifier(MOD_SOURCE_ID, "Bleeding", 0.5, true)
end

function relic:OnInit(relicBase, owner)
    self.base = relicBase
    self.owner = owner
end

function relic:OnBattleStart()
    if RunManager.instance == nil or RunManager.instance.battleManager == nil then return end
    local enemies = RunManager.instance.battleManager.EnemyTeam
    if enemies == nil then return end
    for i = 0, enemies.Count - 1 do
        local ctrl = enemies[i]
        if ctrl ~= nil and ctrl.controlledCharacter ~= nil then
            applyBleedExtension(ctrl.controlledCharacter)
        end
    end
end

function relic:OnAfterGiveEffect(info)
    if self.owner == nil or self.owner.character == nil then return end
    if info == nil or info.target == nil or info.target == self.owner.character then return end
    if info.effect ~= nil and info.effect.Data ~= nil and info.effect.Data.effectName == "Bleeding" then
        applyBleedExtension(info.target)
    end
end

function relic:GetDescription(relicBase, template)
    return template
end

return relic
