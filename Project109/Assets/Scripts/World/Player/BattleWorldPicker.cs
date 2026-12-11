using CardTypes;
using UnityEngine;

/// <summary>
/// 전투 화면의 스크린 좌표로부터 타일 및 3D 캐릭터 콜라이더를 레이캐스트(NonAlloc)하고,
/// 타깃팅 유형에 따라 캐릭터 타일로 스냅 보정하는 월드 피킹 전담 클래스.
/// </summary>
public class BattleWorldPicker
{
    private readonly BattleTargetQuery _targetQuery;
    private readonly RaycastHit[] _characterRaycastHits = new RaycastHit[16];

    public BattleWorldPicker(BattleTargetQuery targetQuery)
    {
        _targetQuery = targetQuery;
    }

    /// <summary>
    /// 화면 스크린 좌표로부터 해당 위치의 인게임 타일을 감지합니다.
    /// </summary>
    public Tile GetTileFromScreenPosition(Vector2 pos)
    {
        if (Camera.main == null) return null;

        Ray ray = Camera.main.ScreenPointToRay(pos);
        Tile targetTile = null;

        // 1. Tile 레이어 우선 레이캐스트 (히트 지점 기준 육각 Voronoi 피킹 우선)
        int tileMask = LayerMask.GetMask("Tile");
        if (tileMask != 0 && Physics.Raycast(ray, out RaycastHit tileHit, 10000.0f, tileMask))
        {
            if (GameMap.current != null)
            {
                targetTile = GameMap.current.GetTileAtWorldPosition(tileHit.point);
            }
            if (targetTile == null)
            {
                targetTile = tileHit.collider.GetComponentInParent<Tile>();
            }
        }

        // 2. Tile 레이어 히트 실패 시 일반 레이캐스트 (장애물 레이어 제외)
        int obstacleLayerMask = LayerMask.GetMask("Obstacle");
        int generalMask = Physics.DefaultRaycastLayers & ~obstacleLayerMask;
        if (targetTile == null && Physics.Raycast(ray, out RaycastHit generalHit, 10000.0f, generalMask))
        {
            targetTile = generalHit.collider.GetComponentInParent<Tile>();
            if (targetTile == null && GameMap.current != null)
            {
                targetTile = GameMap.current.GetTileAtWorldPosition(generalHit.point);
            }
        }

        // 3. 지면 평면(Y=0)과의 교차점 탐색
        if (targetTile == null)
        {
            Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
            if (groundPlane.Raycast(ray, out float enter))
            {
                if (GameMap.current != null)
                {
                    targetTile = GameMap.current.GetTileAtWorldPosition(ray.GetPoint(enter));
                }
            }
        }

        return targetTile;
    }

    /// <summary>
    /// 지정된 타깃팅 타입 기준으로 캐릭터가 레이캐스트/스냅 후보에 부합하는지 판정합니다.
    /// </summary>
    public bool IsCharacterEligibleForScreenSnap(Character candidate, TargetType? filterTargetType)
    {
        if (candidate == null || candidate.isDead)
        {
            return false;
        }

        if (!filterTargetType.HasValue)
        {
            return true;
        }

        switch (filterTargetType.Value)
        {
            case TargetType.SingleEnemy:
            case TargetType.MultiEnemy:
                return _targetQuery != null && _targetQuery.IsCharacterMatchingTargetType(candidate, isFriendlyTarget: false);

            case TargetType.SingleAlly:
                return _targetQuery != null && _targetQuery.IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true);

            default:
                return true;
        }
    }

    /// <summary>
    /// 화면 스크린 좌표로부터 캐릭터(플레이어/적) 콜라이더를 우선 레이캐스트하고, 미스 시 타일 점유 캐릭터로 폴백 감지합니다.
    /// 적 지정형 타깃팅 중 카메라 앞쪽의 플레이어/아군 콜라이더가 뒤편 적을 가리는 경우를 방지하기 위해 RaycastNonAlloc으로 유효 대상만 필터링합니다.
    /// </summary>
    public Character TryGetCharacterFromScreenPosition(Vector2 pos, Tile fallbackTile, TargetType? filterTargetType = null, Character excludeCharacter = null)
    {
        if (Camera.main != null)
        {
            Ray ray = Camera.main.ScreenPointToRay(pos);
            int charMask;
            if (filterTargetType == TargetType.SingleEnemy || filterTargetType == TargetType.MultiEnemy)
            {
                charMask = LayerMask.GetMask("Enemy");
                if (charMask == 0)
                {
                    charMask = LayerMask.GetMask("Player", "Enemy");
                }
            }
            else
            {
                charMask = LayerMask.GetMask("Player", "Enemy");
            }

            if (charMask != 0)
            {
                int hitCount = Physics.RaycastNonAlloc(ray, _characterRaycastHits, 10000f, charMask, QueryTriggerInteraction.Collide);
                Character closestChar = null;
                float closestDistance = float.MaxValue;

                for (int i = 0; i < hitCount; i++)
                {
                    Collider hitCollider = _characterRaycastHits[i].collider;
                    if (hitCollider == null) continue;

                    Character hitChar = hitCollider.GetComponentInParent<Character>();
                    if (excludeCharacter != null && ReferenceEquals(hitChar, excludeCharacter)) continue;
                    if (!IsCharacterEligibleForScreenSnap(hitChar, filterTargetType)) continue;

                    float dist = _characterRaycastHits[i].distance;
                    if (dist < closestDistance)
                    {
                        closestDistance = dist;
                        closestChar = hitChar;
                    }
                }

                if (closestChar != null)
                {
                    return closestChar;
                }
            }
        }

        if (fallbackTile != null &&
            (excludeCharacter == null || !ReferenceEquals(fallbackTile.occupyingCharacter, excludeCharacter)) &&
            IsCharacterEligibleForScreenSnap(fallbackTile.occupyingCharacter, filterTargetType))
        {
            return fallbackTile.occupyingCharacter;
        }

        return null;
    }

    /// <summary>
    /// 화면 스크린 좌표 아래에 위치한 살아있는 캐릭터를 3D 콜라이더 우선, 미스 시 타일 점유자 폴백으로 조회합니다.
    /// </summary>
    public Character PickHoveredWorldCharacter(Vector2 screenPos)
    {
        Character direct = TryGetCharacterFromScreenPosition(screenPos, fallbackTile: null, filterTargetType: null);
        if (direct != null)
        {
            return direct;
        }

        Tile hoveredTile = GetTileFromScreenPosition(screenPos);
        if (hoveredTile != null && hoveredTile.occupyingCharacter != null && !hoveredTile.occupyingCharacter.isDead)
        {
            return hoveredTile.occupyingCharacter;
        }

        return null;
    }

    /// <summary>
    /// 타깃팅 모드 중 35도 경사 카메라에서 3D 캐릭터 콜라이더를 우선 감지하고, 단일/아군 지정형 카드의 경우 해당 캐릭터 타일로 좌표를 보정합니다.
    /// </summary>
    public Tile ResolveTargetingTileWithCharacterSnap(Vector2 screenPos, Tile rayTile, TargetType targetType, out Character directChar)
    {
        bool shouldFilterSnap = targetType == TargetType.SingleEnemy
            || targetType == TargetType.MultiEnemy
            || targetType == TargetType.SingleAlly;
        directChar = TryGetCharacterFromScreenPosition(screenPos, rayTile, shouldFilterSnap ? targetType : (TargetType?)null);
        if (shouldFilterSnap
            && directChar != null
            && !directChar.isDead
            && directChar.characterMove != null)
        {
            Tile charTile = directChar.characterMove.GetCurrentTile();
            if (charTile != null)
            {
                return charTile;
            }
        }
        return rayTile;
    }
}
