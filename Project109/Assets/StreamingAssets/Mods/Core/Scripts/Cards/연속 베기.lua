local card = {}

function card:OnInit(cardBase, owner)
    self.base = cardBase
end

function card:GetDescription(cardBase, template)
    return (template:gsub("{damage}", tostring(cardBase:GetFormattedValue("damage")))
                    :gsub("{hits}", tostring(cardBase:GetFormattedValue("hits"))))
end

function card:Execute(cardInfo)
    local caster = cardInfo.caster
    local dmg = self.base:GetEffectiveValue("damage")
    local hits = math.floor(self.base:GetEffectiveValue("hits"))
    if cardInfo.targets ~= nil then
        for i = 0, cardInfo.targets.Count - 1 do
            local target = cardInfo.targets[i]
            if target ~= nil and not target.isDead then
                for h = 1, hits do
                    if target.isDead or caster.isDead then break end
                    target:TakeDamage(caster, dmg, EventStructs.DamageFlag.Normal)
                end
            end
        end
    end
end

return card