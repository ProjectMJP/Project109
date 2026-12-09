using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class ExploreNode
{
    public int floor; // 세로줄(Layer)
    public int index; // 층 내 순번

    public EncounterData encounterData = new EncounterData();
    
    // 이 노드에서 다음으로 이동 가능한 노드의 인덱스(같은 다음 층의 index)들
    public List<int> nextNodeIndices = new List<int>();
    
    public bool isNodeChanged; // 노드 타입이 한 번 이상 변경되었는지 여부
    public bool isRevealed;    // 안개/가림이 해제되어 노드 정보가 시각적으로 공개되었는지 여부
    public bool isCleared;     // 해당 노드의 전투/이벤트가 클리어되었는지 여부
    public bool isVisited;     // 플레이어가 해당 노드를 방문(경유)했는지 여부
    public bool isExtraInteractableUsed; // 천리안(Insight) 등 전투 노드에 부가 배치된 신단/상호작용 사용 완료 여부

    // 진엔딩 열쇠 노드 구분 및 안개 시야 관통 전역 마커 플래그
    public TruthKeyType truthKeyType = TruthKeyType.None;
    public bool bypassFogOfWar;

    public bool IsKeyNode => truthKeyType != TruthKeyType.None;
    public bool ShouldShowGlobalMarker => bypassFogOfWar || truthKeyType != TruthKeyType.None;
    
    public ExploreNode()
    {
    }

    public ExploreNode(int floor, int index)
    {
        this.floor = floor;
        this.index = index;
        this.isRevealed = false;
        this.isCleared = false;
        this.isVisited = false;
    }
}
