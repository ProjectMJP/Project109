local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end

    local shield = self.base:GetEffectiveValue("shield")
    if GameMap.current ~= nil and caster.characterMove ~= nil then
        local destTile = GameMap.current:GetTile(cardInfo.targetPosition)
        if destTile ~= nil and destTile:CanEnter(caster.characterMove) then
            caster:DashToTile(destTile)
        end
    end

    if not caster.isDead and shield > 0 then
        caster:TakeShield(EventStructs.ShieldInfo(caster, caster, shield, 1))
    end
end

return card
