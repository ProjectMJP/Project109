using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전투 중 플레이어 캐릭터의 이동 범위 계산, 비주얼 인디케이터 표시, 이동 명령 실행을 전담하는 클래스.
/// PlayerBattleController에 의해 소유 및 관리됩니다.
/// </summary>
public class PlayerBattleMove
{
    private readonly CharacterMove characterMove;
    private readonly List<Tile> _previewPathBuffer = new List<Tile>(16);
    private Tile _lastPreviewTargetTile;

    public List<Tile> canMoveTiles { get; private set; }

    /// <summary>현재 이동 모드 호버 미리보기로 계산된 실제 이동 경로입니다.</summary>
    public IReadOnlyList<Tile> CurrentPreviewPath => _previewPathBuffer;

    /// <summary>현재 이동 루트 미리보기가 표시 중인 호버 목표 타일입니다.</summary>
    public Tile CurrentPreviewTargetTile => _lastPreviewTargetTile;

    public PlayerBattleMove(CharacterMove characterMove)
    {
        this.characterMove = characterMove;
        this.canMoveTiles = new List<Tile>();
    }

    private GameMap ResolveGameMap(Tile targetTile, Tile startTile)
    {
        if (targetTile != null && targetTile.ownerMap != null) return targetTile.ownerMap;
        if (startTile != null && startTile.ownerMap != null) return startTile.ownerMap;
        return GameMap.current;
    }

    /// <summary>
    /// 인디케이터나 캐시를 변경하지 않고, 현재 위치에서 1칸 이상 실제로 이동 가능한 인접 타일이 존재하는지 무할당으로 판정합니다.
    /// </summary>
    public bool HasReachableTile()
    {
        if (characterMove == null) return false;

        Character ch = characterMove.character;
        if (ch != null && (ch.IsVoluntaryMoveBlocked() || ch.GetAffordableMoveTiles() <= 0))
        {
            return false;
        }

        Tile currentTile = characterMove.GetCurrentTile();
        GameMap gameMap = ResolveGameMap(null, currentTile);
        if (currentTile == null || gameMap == null)
        {
            return true;
        }

        Vector2Int origin = currentTile.GetCoord();
        for (int dir = 0; dir < 6; dir++)
        {
            Vector2Int neighborCoord = HexMath.Step(origin, (LookDirection)dir, 1);
            Tile neighbor = gameMap.GetTile(neighborCoord.x, neighborCoord.y);
            if (neighbor != null && neighbor.CanEnter(characterMove))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 현재 타일 기준으로 캐릭터의 이동 가능 범위 타일들을 계산하고 인디케이터를 활성화합니다.
    /// </summary>
    public void CheckCanMoveTiles()
    {
        _lastPreviewTargetTile = null;
        _previewPathBuffer.Clear();

        if (characterMove == null) return;

        Tile currentTile = characterMove.GetCurrentTile();
        if (currentTile == null) return;

        GameMap gameMap = ResolveGameMap(null, currentTile);
        if (gameMap == null) return;

        int maxDistance = (characterMove.character != null)
            ? characterMove.character.GetAffordableMoveTiles()
            : 0;
        if (canMoveTiles == null) canMoveTiles = new List<Tile>();
        gameMap.GetReachableTiles(currentTile, maxDistance, characterMove, canMoveTiles);

        var indicator = gameMap.GetMoveRangeIndicator();
        if (indicator != null)
        {
            indicator.gameObject.SetActive(true);
            indicator.ShowWalkableTiles(canMoveTiles, gameMap.GetTileMap());
        }
    }

    /// <summary>
    /// 이동 모드에서 호버된 타일이 이동 가능한 타일이면 실제 클릭 시 따라갈 최단 경로를 계산해 미리보기로 표시합니다.
    /// 동일 타일 재호버 시 재계산을 스킵하며, 이동 불가 타일이나 null이면 미리보기를 즉시 정리합니다.
    /// </summary>
    public void UpdateMoveRoutePreview(Tile hoveredTile)
    {
        if (hoveredTile == _lastPreviewTargetTile)
        {
            return;
        }

        _lastPreviewTargetTile = hoveredTile;

        if (hoveredTile == null || characterMove == null || canMoveTiles == null || !canMoveTiles.Contains(hoveredTile))
        {
            ClearMoveRoutePreviewVisualOnly();
            return;
        }

        if (characterMove.character != null &&
            (characterMove.character.isDead ||
             characterMove.character.currentState != CharacterState.Idle ||
             characterMove.character.GetAffordableMoveTiles() <= 0))
        {
            ClearMoveRoutePreviewVisualOnly();
            return;
        }

        if (!hoveredTile.CanEnter(characterMove))
        {
            ClearMoveRoutePreviewVisualOnly();
            return;
        }

        Tile startTile = characterMove.GetCurrentTile();
        GameMap gameMap = ResolveGameMap(hoveredTile, startTile);
        if (startTile == null || gameMap == null)
        {
            ClearMoveRoutePreviewVisualOnly();
            return;
        }

        gameMap.FindPathNonAlloc(startTile, hoveredTile, _previewPathBuffer, characterMove.capabilities);
        if (_previewPathBuffer.Count == 0 ||
            (characterMove.character != null && !characterMove.character.CanAffordMoveSteps(_previewPathBuffer.Count)))
        {
            ClearMoveRoutePreviewVisualOnly();
            return;
        }

        MapMoveRangeIndicator indicator = gameMap.GetMoveRangeIndicator();
        if (indicator != null)
        {
            indicator.ShowMovePathPreview(_previewPathBuffer);
        }
    }

    /// <summary>
    /// 현재 표시 중인 이동 루트 미리보기와 호버 타일 캐시를 즉시 정리합니다.
    /// </summary>
    public void ClearMoveRoutePreview()
    {
        _lastPreviewTargetTile = null;
        ClearMoveRoutePreviewVisualOnly();
    }

    private void ClearMoveRoutePreviewVisualOnly()
    {
        _previewPathBuffer.Clear();

        Tile currentTile = (characterMove != null) ? characterMove.GetCurrentTile() : null;
        GameMap gameMap = ResolveGameMap(null, currentTile);
        MapMoveRangeIndicator indicator = (gameMap != null) ? gameMap.GetMoveRangeIndicator() : null;
        if (indicator != null)
        {
            indicator.ClearMovePathPreview();
        }
    }

    /// <summary>
    /// 이전에 검색하여 얻은 플레이어가 움직일 수 있는 타일 정보들을 초기화합니다.
    /// </summary>
    public void ClearCanMoveTiles()
    {
        _lastPreviewTargetTile = null;
        _previewPathBuffer.Clear();

        for (int index = 0; index < canMoveTiles.Count; index++)
        {
            if (canMoveTiles[index] != null)
            {
                canMoveTiles[index].SetMoveIndicator(false);
            }
        }
        canMoveTiles.Clear();

        Tile currentTile = (characterMove != null) ? characterMove.GetCurrentTile() : null;
        GameMap gameMap = ResolveGameMap(null, currentTile);

        var indicator = (gameMap != null) ? gameMap.GetMoveRangeIndicator() : null;
        if (indicator != null)
        {
            indicator.ClearMovePathPreview();
            indicator.ClearAllTiles(gameMap.GetTileMap());
            indicator.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// 외부(PlayerBattleController)에서 이동 모드일 때 클릭된 타일을 전달받아 이동을 실행합니다.
    /// 이동 시작에 성공하면 true, 실패하거나 불가하면 false를 반환하며, 완료 시 onMoveCompleted 콜백을 호출합니다.
    /// </summary>
    public bool ExecuteMoveToTile(Tile targetTile, Action onMoveCompleted = null)
    {
        if (characterMove == null || targetTile == null) return false;

        // 캐릭터가 Idle 상태가 아닌 경우 무시
        if (characterMove.character != null && characterMove.character.currentState != CharacterState.Idle)
        {
            return false;
        }

        if (canMoveTiles.Contains(targetTile))
        {
            if (characterMove.character != null &&
                (characterMove.character.IsVoluntaryMoveBlocked() || characterMove.character.GetAffordableMoveTiles() <= 0))
            {
                Debug.LogWarning("[PlayerBattleMove] 이동에 필요한 스태미나가 부족하거나 속박(Root)/고정(Anchored)/이동 봉쇄 상태여서 이동할 수 없습니다.");
                return false;
            }

            if (!targetTile.CanEnter(characterMove))
            {
                Debug.LogWarning("[PlayerBattleMove] 목표 타일에 진입할 수 없습니다.");
                return false;
            }

            Debug.Log("[PlayerBattleMove] 이동 목표 타일: " + targetTile.GetCoordToString());

            // 1. 경로 탐색 및 실제 이동 명령
            Tile startTile = characterMove.GetCurrentTile();
            GameMap gameMap = null;
            if (targetTile != null && targetTile.ownerMap != null) gameMap = targetTile.ownerMap;
            else if (startTile != null && startTile.ownerMap != null) gameMap = startTile.ownerMap;
            else gameMap = GameMap.current;
            if (gameMap != null)
            {
                MoverCapability caps = characterMove.capabilities;
                List<Tile> movePath = gameMap.FindPath(startTile, targetTile, caps);
                if (movePath != null && movePath.Count > 0)
                {
                    if (characterMove.character != null && !characterMove.character.CanAffordMoveSteps(movePath.Count))
                    {
                        int requiredStamina = characterMove.character.CalculateMoveStaminaCost(movePath.Count);
                        Debug.LogWarning($"[PlayerBattleMove] 실제 경로 비용({requiredStamina}, {movePath.Count}칸)이 보유 스태미나({characterMove.character.CurStaminaInt})를 초과하여 이동할 수 없습니다.");
                        return false;
                    }

                    // 실제 이동한 스텝 단위로 이동 스태미나 차감 (Root/Stun/AcidZone 중단 시 실제 이동 칸만 차감)
                    characterMove.MoveAlongPath(movePath, targetTile, onComplete: onMoveCompleted, trackCamera: true, consumeMoveStamina: true);
                    return true;
                }
            }
        }

        return false;
    }
}
