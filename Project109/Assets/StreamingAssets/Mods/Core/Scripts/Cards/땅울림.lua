local card = {}
function card:OnInit(cardBase, owner)
    self.base = cardBase
end
function card:GetDescription(cardBase, template)
    local baseDamage = cardBase:GetFormattedValue("damage")
    local vulnerable = cardBase:GetFormattedValue("vulnerable")
    local weak = cardBase:GetFormattedValue("weak")
    return (template:gsub("{damage}", tostring(baseDamage))
                    :gsub("{vulnerable}", tostring(vulnerable))
                    :gsub("{weak}", tostring(weak)))
end
function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if cardInfo.targets ~= nil then
        local baseDamage = self.base:GetEffectiveValue("damage")
        local vulnerable = self.base:GetEffectiveValue("vulnerable")
        local weak = self.base:GetEffectiveValue("weak")
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            target:TakeDamage(caster, baseDamage)
            target:TakeEffect(caster, "Vulnerable", vulnerable, 0)
            target:TakeEffect(caster, "Weakness", weak, 0)
        end
    end
end
return card