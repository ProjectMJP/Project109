local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return template
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    if caster == nil or cardInfo.targets == nil or cardInfo.targets.Count == 0 then return end
    local target = cardInfo.targets[0]
    if target == nil or target.isDead then return end

    local curBleed = target:GetEffectStack("Bleeding")
    if curBleed > 0 then
        target:TakeEffect(caster, "Bleeding", curBleed, 3.0)
    end
end

return card