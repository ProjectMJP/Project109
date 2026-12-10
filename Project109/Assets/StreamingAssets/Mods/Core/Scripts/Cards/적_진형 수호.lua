local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{shield}", tostring(cardBase:GetFormattedValue("shield")))
                    :gsub("{allyShield}", tostring(cardBase:GetFormattedValue("allyShield"))))
end

function card:Execute(info)
    local caster = info.caster
    if caster == nil or caster.isDead then return end
    local selfShield = self.base:GetEffectiveValue("shield")
    local allyShield = self.base:GetEffectiveValue("allyShield")

    caster:TakeShield(caster, selfShield)
    if info.targets ~= nil then
        for i = 0, info.targets.Count - 1 do
            local ally = info.targets[i]
            if ally ~= nil and ally ~= caster and not ally.isDead then
                ally:TakeShield(caster, allyShield)
            end
        end
    end
end

return card
