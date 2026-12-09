local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{strengthPerStack}", tostring(cardBase:GetFormattedValue("strengthPerStack"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or caster.isDead then return end
    local perStack = math.floor(self.base:GetEffectiveValue("strengthPerStack"))

    local stacks = 0
    if caster.isFreeFrenzyThisTurn then
        stacks = caster:GetEffectStack("Frenzy")
    else
        stacks = caster:ConsumeAllEffectStacks("Frenzy")
    end

    if stacks > 0 then
        caster:TakeEffect(caster, "Strength", stacks * perStack, 0)
    end
end

return card