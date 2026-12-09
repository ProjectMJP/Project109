local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{attacks}", tostring(cardBase:GetFormattedValue("attacks"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local attacks = math.floor(self.base:GetEffectiveValue("attacks"))
    caster:TakeEffect(caster, "SharpenBlade", attacks, 1)
end

return card