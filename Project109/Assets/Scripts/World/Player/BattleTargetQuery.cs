using System.Collections.Generic;
using CardTypes;
using UnityEngine;

/// <summary>
/// 전투 중 플레이어 시전자 기준으로 전장 대상(적, 아군, 파괴 가능 오브젝트, 좌표 내 유닛)을 탐색하는 쿼리 전담 클래스.
/// </summary>
public class BattleTargetQuery
{
    private readonly Character _controlledCharacter;
    private readonly List<ICharacterController> _combatantsScratch = new List<ICharacterController>(16);

    public BattleTargetQuery(Character controlledCharacter)
    {
        _controlledCharacter = controlledCharacter;
    }

    private List<ICharacterController> AcquireCombatantsScratch()
    {
        RunManager.instance.battleManager.FillAllCombatantsNonAlloc(_combatantsScratch);
        return _combatantsScratch;
    }

    /// <summary>
    /// 플레이어 기준 육각 사거리 내에 살아있는 적 캐릭터가 1명 이상 존재하는지 GC 할당 없이 검사합니다.
    /// </summary>
    public bool HasEnemiesInRange(int minDistance, int maxDistance)
    {
        Tile playerTile = (_controlledCharacter != null && _controlledCharacter.characterMove != null)
            ? _controlledCharacter.characterMove.GetCurrentTile()
            : null;

        if (playerTile == null)
        {
            return false;
        }

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                if (combatant == null || combatant.controlledCharacter == null) continue;
                if (ReferenceEquals(combatant.controlledCharacter, _controlledCharacter)) continue;
                if (combatant.controlledCharacter.isDead) continue;
                if (_controlledCharacter != null && !_controlledCharacter.IsHostileTo(combatant.controlledCharacter)) continue;

                CharacterMove enemyMove = combatant.controlledCharacter.characterMove;
                if (enemyMove != null && enemyMove.GetCurrentTile() != null)
                {
                    int dist = Tile.GetDistance(playerTile, enemyMove.GetCurrentTile());
                    if (dist >= minDistance && dist <= maxDistance)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        if (GameMap.current != null)
        {
            for (int c = 0; c < GameMap.current.mapColumn; c++)
            {
                for (int r = 0; r < GameMap.current.mapRow; r++)
                {
                    Tile tile = GameMap.current.GetTile(c, r);
                    Character candidate = tile != null ? tile.occupyingCharacter : null;
                    if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget: false)) continue;

                    int dist = Tile.GetDistance(playerTile, tile);
                    if (dist >= minDistance && dist <= maxDistance)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 전장에 살아있는 적 캐릭터가 1명 이상 존재하는지 GC 할당 없이 검사합니다.
    /// </summary>
    public bool HasAnyLivingEnemy()
    {
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                if (combatant == null || combatant.controlledCharacter == null) continue;
                if (ReferenceEquals(combatant.controlledCharacter, _controlledCharacter)) continue;
                if (combatant.controlledCharacter.isDead) continue;
                if (_controlledCharacter != null && !_controlledCharacter.IsHostileTo(combatant.controlledCharacter)) continue;

                return true;
            }
            return false;
        }

        if (GameMap.current != null)
        {
            for (int c = 0; c < GameMap.current.mapColumn; c++)
            {
                for (int r = 0; r < GameMap.current.mapRow; r++)
                {
                    Tile tile = GameMap.current.GetTile(c, r);
                    Character candidate = tile != null ? tile.occupyingCharacter : null;
                    if (IsCharacterMatchingTargetType(candidate, isFriendlyTarget: false))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 시전자 기준 육각 사거리 내에 살아있는 아군 캐릭터가 1명 이상 존재하는지 GC 할당 없이 검사합니다.
    /// (minDistance == 0이면 시전자 자신도 포함됩니다.)
    /// </summary>
    public bool HasAlliesInRange(int minDistance, int maxDistance)
    {
        Tile originTile = (_controlledCharacter != null && _controlledCharacter.characterMove != null)
            ? _controlledCharacter.characterMove.GetCurrentTile()
            : null;

        if (originTile == null)
        {
            return false;
        }

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                Character candidate = combatant != null ? combatant.controlledCharacter : null;
                if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true)) continue;

                Tile candidateTile = candidate.characterMove != null ? candidate.characterMove.GetCurrentTile() : null;
                if (candidateTile != null)
                {
                    int dist = Tile.GetDistance(originTile, candidateTile);
                    if (dist >= minDistance && dist <= maxDistance)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        if (GameMap.current != null)
        {
            for (int c = 0; c < GameMap.current.mapColumn; c++)
            {
                for (int r = 0; r < GameMap.current.mapRow; r++)
                {
                    Tile tile = GameMap.current.GetTile(c, r);
                    Character candidate = tile != null ? tile.occupyingCharacter : null;
                    if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true)) continue;

                    int dist = Tile.GetDistance(originTile, tile);
                    if (dist >= minDistance && dist <= maxDistance)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 시전자 기준 육각 사거리 내에 위치한 살아있는 모든 아군 캐릭터 목록을 가져옵니다.
    /// </summary>
    public List<Character> GetAlliesInRange(int minDistance, int maxDistance)
    {
        List<Character> allies = new List<Character>();
        Tile originTile = (_controlledCharacter != null && _controlledCharacter.characterMove != null)
            ? _controlledCharacter.characterMove.GetCurrentTile()
            : null;

        if (originTile == null) return allies;

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                Character candidate = combatant != null ? combatant.controlledCharacter : null;
                if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true)) continue;

                Tile candidateTile = candidate.characterMove != null ? candidate.characterMove.GetCurrentTile() : null;
                if (candidateTile != null)
                {
                    int dist = Tile.GetDistance(originTile, candidateTile);
                    if (dist >= minDistance && dist <= maxDistance && !ContainsCharacter(allies, candidate))
                    {
                        allies.Add(candidate);
                    }
                }
            }
            return allies;
        }

        if (GameMap.current != null)
        {
            for (int c = 0; c < GameMap.current.mapColumn; c++)
            {
                for (int r = 0; r < GameMap.current.mapRow; r++)
                {
                    Tile tile = GameMap.current.GetTile(c, r);
                    Character candidate = tile != null ? tile.occupyingCharacter : null;
                    if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true)) continue;

                    int dist = Tile.GetDistance(originTile, tile);
                    if (dist >= minDistance && dist <= maxDistance && !ContainsCharacter(allies, candidate))
                    {
                        allies.Add(candidate);
                    }
                }
            }
        }

        return allies;
    }

    /// <summary>
    /// 전장에 살아있는 아군 캐릭터가 1명 이상 존재하는지 검사합니다.
    /// </summary>
    public bool HasAnyLivingAlly()
    {
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                Character candidate = combatant != null ? combatant.controlledCharacter : null;
                if (IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true))
                {
                    return true;
                }
            }
            return false;
        }

        if (GameMap.current != null)
        {
            for (int c = 0; c < GameMap.current.mapColumn; c++)
            {
                for (int r = 0; r < GameMap.current.mapRow; r++)
                {
                    Tile tile = GameMap.current.GetTile(c, r);
                    Character candidate = tile != null ? tile.occupyingCharacter : null;
                    if (IsCharacterMatchingTargetType(candidate, isFriendlyTarget: true))
                    {
                        return true;
                    }
                }
            }
        }

        return _controlledCharacter != null && !_controlledCharacter.isDead;
    }

    /// <summary>
    /// 전장에 살아있는 모든 아군 캐릭터 목록을 반환합니다.
    /// </summary>
    public List<Character> GetAllLivingAllies()
    {
        List<Character> allies = new List<Character>();
        CollectAllMatchingCombatants(isFriendlyTarget: true, allies);
        return allies;
    }

    /// <summary>
    /// 플레이어 기준 육각 사거리 내에 위치한 살아있는 모든 적 캐릭터 목록을 가져옵니다.
    /// </summary>
    public List<Character> GetEnemiesInRange(int minDistance, int maxDistance)
    {
        List<Character> enemies = new List<Character>();
        Tile playerTile = (_controlledCharacter != null && _controlledCharacter.characterMove != null)
            ? _controlledCharacter.characterMove.GetCurrentTile()
            : null;

        if (playerTile == null)
        {
            return enemies;
        }

        CollectEnemiesInRangeNonAlloc(playerTile, minDistance, maxDistance, enemies);
        return enemies;
    }

    /// <summary>
    /// 플레이어 기준 맨해튼 사거리 내에 위치한 파괴 가능한 오브젝트(DestructibleObject)가 존재하는지 확인합니다.
    /// </summary>
    public bool HasDestructiblesInRange(int minDistance, int maxDistance)
    {
        Tile playerTile = (_controlledCharacter != null && _controlledCharacter.characterMove != null)
            ? _controlledCharacter.characterMove.GetCurrentTile()
            : null;
        if (playerTile == null || GameMap.current == null) return false;

        GameMap map = GameMap.current;
        for (int c = 0; c < map.mapColumn; c++)
        {
            for (int r = 0; r < map.mapRow; r++)
            {
                Tile tile = map.GetTile(c, r);
                if (tile != null && tile.occupyingDestructible != null && !tile.occupyingDestructible.isDead)
                {
                    int dist = Tile.GetDistance(playerTile, tile);
                    if (dist >= minDistance && dist <= maxDistance)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 전장에 살아있는 모든 적 캐릭터 목록을 반환합니다.
    /// </summary>
    public List<Character> GetAllLivingEnemies()
    {
        List<Character> enemies = new List<Character>();
        CollectAllMatchingCombatants(isFriendlyTarget: false, enemies);
        return enemies;
    }

    private System.Random _targetRng = new System.Random();

    /// <summary>현재 무작위 타깃 추첨 RNG에 주입된 시드 값입니다.</summary>
    public int CurrentRandomSeed { get; private set; }

    /// <summary>
    /// 무작위 타깃 추첨 전용 System.Random 시드를 주입합니다. (전역 UnityEngine.Random 미오염)
    /// </summary>
    public void SetRandomSeed(int seed)
    {
        CurrentRandomSeed = seed;
        _targetRng = new System.Random(seed);
    }

    /// <summary>
    /// 전용 시드 RNG로 [minInclusive, maxExclusive) 범위의 정수를 반환합니다. (전역 UnityEngine.Random 미오염)
    /// </summary>
    public int NextRandomRange(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive) return minInclusive;
        System.Random rng = _targetRng ?? (_targetRng = new System.Random());
        return rng.Next(minInclusive, maxExclusive);
    }

    /// <summary>
    /// 후보 리스트 중 지정된 수량만큼 대상을 전용 시드 RNG로 무작위 추첨합니다. (중복 허용 여부 옵션 반영)
    /// </summary>
    public List<Character> PickRandomTargets(List<Character> candidates, int count, bool allowDuplicate, System.Random rngOverride = null)
    {
        List<Character> result = new List<Character>();
        if (candidates == null || candidates.Count == 0 || count <= 0) return result;

        System.Random rng = rngOverride ?? _targetRng ?? new System.Random();
        if (allowDuplicate)
        {
            for (int i = 0; i < count; i++)
            {
                int idx = rng.Next(0, candidates.Count);
                result.Add(candidates[idx]);
            }
        }
        else
        {
            List<Character> pool = new List<Character>(candidates);
            int pickCount = Mathf.Min(count, pool.Count);
            for (int i = 0; i < pickCount; i++)
            {
                int idx = rng.Next(0, pool.Count);
                result.Add(pool[idx]);
                pool.RemoveAt(idx);
            }
        }
        return result;
    }

    /// <summary>
    /// 지정된 타일 좌표 집합에 위치한 유효 대상 캐릭터들을 GC 할당 없이 results 리스트에 중복 없이 추가합니다.
    /// </summary>
    public void CollectCharactersInCoordsNonAlloc(HashSet<Vector2Int> targetCoords, TargetType targetType, List<Character> results)
    {
        if (targetCoords == null || targetCoords.Count == 0 || results == null) return;

        bool isFriendlyTarget = targetType == TargetType.SingleAlly
            || targetType == TargetType.AllAllies
            || targetType == TargetType.Self;

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                if (combatant == null || combatant.controlledCharacter == null) continue;

                Character candidate = combatant.controlledCharacter;
                if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget)) continue;

                CharacterMove cMove = candidate.characterMove;
                Tile currentTile = cMove != null ? cMove.GetCurrentTile() : null;
                if (currentTile != null && targetCoords.Contains(currentTile.GetCoord()) && !ContainsCharacter(results, candidate))
                {
                    results.Add(candidate);
                }
            }
            return;
        }

        if (GameMap.current != null)
        {
            foreach (Vector2Int coord in targetCoords)
            {
                Tile tile = GameMap.current.GetTile(coord);
                if (tile == null || tile.occupyingCharacter == null) continue;

                Character candidate = tile.occupyingCharacter;
                if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget)) continue;

                if (!ContainsCharacter(results, candidate))
                {
                    results.Add(candidate);
                }
            }
        }
    }

    /// <summary>
    /// 지정된 타일 좌표 목록에 위치한 모든 적 캐릭터를 수집합니다.
    /// </summary>
    public List<Character> CollectCharactersInCoords(HashSet<Vector2Int> targetCoords)
    {
        List<Character> foundCharacters = new List<Character>();
        CollectCharactersInCoordsNonAlloc(targetCoords, TargetType.SingleEnemy, foundCharacters);
        return foundCharacters;
    }

    /// <summary>
    /// 기준 타일로부터 맨해튼 사거리 내에 위치한 살아있는 적 캐릭터들을 GC 할당 없이 results 리스트에 추가합니다.
    /// </summary>
    public void CollectEnemiesInRangeNonAlloc(Tile originTile, int minDistance, int maxDistance, List<Character> results)
    {
        if (originTile == null || results == null) return;

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                Character candidate = combatant != null ? combatant.controlledCharacter : null;
                if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget: false)) continue;

                Tile candidateTile = candidate.characterMove != null ? candidate.characterMove.GetCurrentTile() : null;
                if (candidateTile == null) continue;

                int dist = Tile.GetDistance(originTile, candidateTile);
                if (dist >= minDistance && dist <= maxDistance && !ContainsCharacter(results, candidate))
                {
                    results.Add(candidate);
                }
            }
            return;
        }

        if (GameMap.current != null)
        {
            for (int c = 0; c < GameMap.current.mapColumn; c++)
            {
                for (int r = 0; r < GameMap.current.mapRow; r++)
                {
                    Tile tile = GameMap.current.GetTile(c, r);
                    Character candidate = tile != null ? tile.occupyingCharacter : null;
                    if (!IsCharacterMatchingTargetType(candidate, isFriendlyTarget: false)) continue;

                    int dist = Tile.GetDistance(originTile, tile);
                    if (dist >= minDistance && dist <= maxDistance && !ContainsCharacter(results, candidate))
                    {
                        results.Add(candidate);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 전장에 살아있는 아군 또는 적군 전체를 GC 할당 없이 results 리스트에 중복 없이 추가합니다.
    /// </summary>
    public void CollectAllMatchingCombatants(bool isFriendlyTarget, List<Character> results)
    {
        if (results == null) return;

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            List<ICharacterController> combatants = AcquireCombatantsScratch();
            for (int i = 0; i < combatants.Count; i++)
            {
                ICharacterController combatant = combatants[i];
                Character candidate = combatant != null ? combatant.controlledCharacter : null;
                if (IsCharacterMatchingTargetType(candidate, isFriendlyTarget) && !ContainsCharacter(results, candidate))
                {
                    results.Add(candidate);
                }
            }
            return;
        }

        if (GameMap.current != null)
        {
            for (int c = 0; c < GameMap.current.mapColumn; c++)
            {
                for (int r = 0; r < GameMap.current.mapRow; r++)
                {
                    Tile tile = GameMap.current.GetTile(c, r);
                    Character candidate = tile != null ? tile.occupyingCharacter : null;
                    if (IsCharacterMatchingTargetType(candidate, isFriendlyTarget) && !ContainsCharacter(results, candidate))
                    {
                        results.Add(candidate);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 후보 캐릭터가 생존 상태이며 지정된 진영(아군/적군) 조건에 부합하는지 판정합니다.
    /// </summary>
    public bool IsCharacterMatchingTargetType(Character candidate, bool isFriendlyTarget)
    {
        if (candidate == null || candidate.isDead) return false;

        if (isFriendlyTarget)
        {
            return _controlledCharacter == null || _controlledCharacter.IsFriendlyTo(candidate);
        }

        if (ReferenceEquals(candidate, _controlledCharacter)) return false;
        return _controlledCharacter == null || _controlledCharacter.IsHostileTo(candidate);
    }

    /// <summary>
    /// 리스트에 동일 참조 캐릭터가 이미 포함되어 있는지 박싱·할당 없이 검사합니다.
    /// </summary>
    public static bool ContainsCharacter(IReadOnlyList<Character> list, Character target)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], target))
            {
                return true;
            }
        }
        return false;
    }
}
