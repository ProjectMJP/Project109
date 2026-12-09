local relic = {}

function relic:OnInit(relicBase, owner)
    self.base  = relicBase
    self.owner = owner
end

function relic:OnTurnStart()
    if self.owner == nil then return end
    local character = self.owner.character
    if character == nil or character.isDead or character.characterMove == nil then return end
    
    local cTile = character.characterMove:GetCurrentTile()
    if cTile == nil then return end
    
    if RunManager.instance == nil or RunManager.instance.battleManager == nil then return end
    local all = RunManager.instance.battleManager:GetAllCombatants()
    if all == nil then return end
    
    for i = 0, all.Count - 1 do
        local ctrl = all[i]
        if ctrl ~= nil then
            local target = ctrl.controlledCharacter
            if target ~= nil and not target.isDead and target.characterMove ~= nil and character:IsHostileTo(target) then
                local tTile = target.characterMove:GetCurrentTile()
                if tTile ~= nil then
                    if cTile:GetDistanceTo(tTile) <= 2 then
                        target:TakeEffect(character, "Weakness", 1, 999)
                    end
                end
            end
        end
    end
end

return relic
