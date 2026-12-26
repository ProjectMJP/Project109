using System.Collections.Generic;

[System.Serializable]
public class BattleData : IIdentifiable
{
    public string battleId;
    public string battleDataName;
    public string dataPath;
    public int battleAppearLevel;
    public string battleLocation;
    public string encountType = "Battle";
    public int threatBudget;
    public int minEnemyCount;
    public int maxEnemyCount;
    public List<string> requiredMonsters;
    public List<string> monsterNames;
    public List<RewardItemConfig> rewards;

    public string ID => !string.IsNullOrEmpty(battleId) ? battleId : dataPath;
}
