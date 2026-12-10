local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage"))))
end

function card:Execute(info)
    local caster = info.caster
    if caster == nil or caster.isDead or info.targets == nil then return end
    local dmg = self.base:GetEffectiveValue("damage")
    for i = 0, info.targets.Count - 1 do
        local target = info.targets[i]
        if target ~= nil and not target.isDead then
            target:TakeDamage(EventStructs.DamageInfo(caster, target, dmg, EventStructs.DamageFlag.Normal))
            if not target.isDead then
                target:TakeEffect(caster, "Stun", 1, 1.5)
                target:AddTemporaryCardToDiscardPile("부상", 1)
            end
        end
    end
end

return card
