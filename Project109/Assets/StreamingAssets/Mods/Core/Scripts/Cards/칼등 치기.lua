local card = {}
function card:OnInit(cardBase, owner)
    self.base = cardBase
end
function card:GetDescription(cardBase, template)
    local baseDamage = cardBase:GetFormattedValue("damage")
    local shield = cardBase:GetFormattedValue("shield")
    return (template:gsub("{damage}", tostring(baseDamage)):gsub("{shield}", tostring(shield)))
end
function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if cardInfo.targets ~= nil and cardInfo.targets.Count > 0 then
        local target = cardInfo.targets[0]
        local baseDamage = self.base:GetEffectiveValue("damage")
        target:TakeDamage(caster, baseDamage)
    end
    if caster ~= nil then
        local shield = self.base:GetEffectiveValue("shield")
        caster:TakeShield(caster, shield, 1)
    end
end
return card