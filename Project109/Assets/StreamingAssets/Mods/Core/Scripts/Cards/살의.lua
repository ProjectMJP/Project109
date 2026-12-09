local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{bleed}", tostring(cardBase:GetFormattedValue("bleed"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local bleed = math.floor(self.base:GetEffectiveValue("bleed"))
    caster:TakeEffect(caster, "Bloodlust", bleed, 1)
end

return card