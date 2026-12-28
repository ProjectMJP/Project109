using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

public delegate UniTask AssetPostLoadStep(AssetCacheManager cacheManager, CancellationToken cancellationToken);

public struct StageMapDataBundle : IIdentifiable
{
    public string stageName;
    public List<MapDataSO> startMapDataList;
    public List<MapDataSO> battleMapDataList;
    public List<MapDataSO> eliteMapDataList;
    public List<MapDataSO> bossMapDataList;
    public List<MapDataSO> secretMapDataList;
    public List<MapDataSO> storeMapDataList;
    public List<MapDataSO> restoreMapDataList;
    public List<MapDataSO> forgeMapDataList;


    public string ID => stageName;
}

public class AssetCacheManager : MonoBehaviour
{
    public static AssetCacheManager instance { get; private set; }
    public bool isLoadComplete { get; private set; } = false;

    private static readonly List<AssetPostLoadStep> _postLoadSteps = new List<AssetPostLoadStep>();

    /// <summary>
    /// Addressable 캐싱과 등록된 후속 부팅 단계가 모두 완료되었을 때 발생합니다.
    /// </summary>
    public static event Action<AssetCacheManager> OnAllDataLoadComplete;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        instance = null;
        _postLoadSteps.Clear();
        OnAllDataLoadComplete = null;
    }

    /// <summary>
    /// 에셋 캐시 완료 직후 순차 실행할 후속 부팅 단계(예: 외부 데이터/YAML 로딩)를 등록합니다.
    /// </summary>
    public static void RegisterPostLoadStep(AssetPostLoadStep step)
    {
        if (step == null || _postLoadSteps.Contains(step))
        {
            return;
        }
        _postLoadSteps.Add(step);
    }

    /// <summary>
    /// 등록된 후속 부팅 단계를 해제합니다.
    /// </summary>
    public static void UnregisterPostLoadStep(AssetPostLoadStep step)
    {
        if (step == null)
        {
            return;
        }
        _postLoadSteps.Remove(step);
    }

    /// <summary>
    /// 등록된 모든 후속 부팅 단계를 비웁니다. (테스트 격리용)
    /// </summary>
    public static void ClearPostLoadSteps()
    {
        _postLoadSteps.Clear();
    }

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;

            if (Application.isPlaying)
            {
                DontDestroyOnLoad(this.gameObject);
            }
        }
        else
        {
            Destroy(this.gameObject);
        }
    }

    public string mapKey = "Map";
    public string modelKey = "Model";
    public string textureKey = "Texture";
    public string uiKey = "UI";
    public string audioKey = "Audio";

    public IList<MapDataSO> mapList;
    private Dictionary<string, MapDataSO> mapDict = new Dictionary<string, MapDataSO>();
    private Dictionary<string, StageMapDataBundle> stageMapDataDict = new Dictionary<string, StageMapDataBundle>(StringComparer.OrdinalIgnoreCase);

    public IList<GameObject> modelList;
    private Dictionary<string, GameObject> modelDict = new Dictionary<string, GameObject>();

    public IList<Sprite> textureList;
    private Dictionary<string, Sprite> textureDict = new Dictionary<string, Sprite>();

    public IList<GameObject> uiList;
    private Dictionary<string, GameObject> uiDict = new Dictionary<string, GameObject>();

    public IList<AudioClip> audioList;
    private Dictionary<string, AudioClip> audioDict = new Dictionary<string, AudioClip>();

    private void Start()
    {
        BootAndCacheAllAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    private async UniTaskVoid BootAndCacheAllAsync(CancellationToken cancellationToken)
    {
        try
        {
            // 1. 맵/모델/텍스처/UI/오디오 Addressables 병렬 비동기 로드
            var (mapResult, modelResult, textureResult, uiResult, audioResult) = await UniTask.WhenAll(
                LoadAndCacheFromAddressableDataAsync<MapDataSO>(mapKey, cancellationToken),
                LoadAndCacheGameObjectFromAddressableDataAsync(modelKey, cancellationToken),
                LoadAndCacheTextureFromAddressableDataAsync(textureKey, cancellationToken),
                LoadAndCacheGameObjectFromAddressableDataAsync(uiKey, cancellationToken),
                LoadAndCacheAudioClipsOptionalAsync(audioKey, cancellationToken));

            cancellationToken.ThrowIfCancellationRequested();

            // 맵 데이터 반영 및 스테이지별 분류 저장
            mapList = mapResult.list;
            mapDict = mapResult.dict ?? new Dictionary<string, MapDataSO>();
            BuildStageMapDataDict(mapList);

            // 모델링 및 오브젝트 데이터 반영
            modelList = modelResult.list;
            modelDict = modelResult.dict ?? new Dictionary<string, GameObject>();

            // 텍스처 데이터 반영
            textureList = textureResult.list;
            textureDict = textureResult.dict ?? new Dictionary<string, Sprite>();

            // UI 데이터 반영
            uiList = uiResult.list;
            uiDict = uiResult.dict ?? new Dictionary<string, GameObject>();

            // 오디오 클립 데이터 반영 (라벨이 없는 환경에서도 에러 없이 통과)
            audioList = audioResult.list;
            audioDict = audioResult.dict ?? new Dictionary<string, AudioClip>();

            await RunPostLoadStepsAndCompleteAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // 오브젝트 파괴 등으로 인한 정상 취소는 무시
        }
    }

    private void BuildStageMapDataDict(IList<MapDataSO> list)
    {
        stageMapDataDict.Clear();
        if (list == null)
        {
            return;
        }

        // 맵 데이터를 스테이지별로 분류하여 저장
        foreach (var mapData in list)
        {
            if (mapData == null)
            {
                continue;
            }

            Debug.Log($"mapData : {mapData.stageName}");
            string locationKey = LocationTypeRegistry.GetCanonicalKey(mapData.locationType);
            if (string.IsNullOrEmpty(locationKey))
            {
                locationKey = LocationTypeRegistry.DefaultLocationKey;
            }
            if (!stageMapDataDict.ContainsKey(locationKey))
            {
                Debug.Log($"stageMapData 추가 : {locationKey}");
                stageMapDataDict[locationKey] = new StageMapDataBundle
                {
                    stageName = mapData.stageName,
                    startMapDataList = new List<MapDataSO>(),
                    battleMapDataList = new List<MapDataSO>(),
                    eliteMapDataList = new List<MapDataSO>(),
                    bossMapDataList = new List<MapDataSO>(),
                    secretMapDataList = new List<MapDataSO>(),
                    storeMapDataList = new List<MapDataSO>(),
                    restoreMapDataList = new List<MapDataSO>(),
                    forgeMapDataList = new List<MapDataSO>()
                };
            }

            switch (mapData.EncountType)
            {
                case EncountType.None:
                    stageMapDataDict[locationKey].startMapDataList.Add(mapData);
                    break;
                case EncountType.Battle:
                    stageMapDataDict[locationKey].battleMapDataList.Add(mapData);
                    break;
                case EncountType.Elite:
                    stageMapDataDict[locationKey].eliteMapDataList.Add(mapData);
                    break;
                case EncountType.Boss:
                    stageMapDataDict[locationKey].bossMapDataList.Add(mapData);
                    break;
                case EncountType.Secret:
                case EncountType.SecretBox:
                    stageMapDataDict[locationKey].secretMapDataList.Add(mapData);
                    break;
                case EncountType.Store:
                    stageMapDataDict[locationKey].storeMapDataList.Add(mapData);
                    break;
                case EncountType.Restore:
                    stageMapDataDict[locationKey].restoreMapDataList.Add(mapData);
                    break;
                case EncountType.Forge:
                    stageMapDataDict[locationKey].forgeMapDataList.Add(mapData);
                    break;
                default:
                    // 미분류 맵 데이터는 기본 전투 맵 풀에 추가하여 누락 방지
                    stageMapDataDict[locationKey].battleMapDataList.Add(mapData);
                    break;
            }
        }
    }

    /// <summary>
    /// 등록된 후속 부팅 단계들을 순서대로 비동기 실행한 뒤 전체 데이터 로드 완료 상태로 전환합니다.
    /// </summary>
    public async UniTask RunPostLoadStepsAndCompleteAsync(CancellationToken cancellationToken = default)
    {
        AssetPostLoadStep[] stepsSnapshot = _postLoadSteps.ToArray();
        for (int i = 0; i < stepsSnapshot.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            AssetPostLoadStep step = stepsSnapshot[i];
            if (step == null)
            {
                continue;
            }

            await step(this, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // 데이터 로드가 정상 완료되었음을 상태 변수로 보존합니다.
        Debug.Log("All Data Load is Complete.");
        isLoadComplete = true;
        OnAllDataLoadComplete?.Invoke(this);
    }

    public async UniTask LoadAllAssetsFromBundleAsync(string key, string bundlePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(bundlePath))
        {
            Debug.Log($"번들 파일을 찾을 수 없습니다. {bundlePath}");
            return;
        }

        // 에셋 번들 로드
        AssetBundleCreateRequest request = AssetBundle.LoadFromFileAsync(bundlePath);
        try
        {
            await request.ToUniTask(cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (request.isDone)
            {
                if (request.assetBundle != null)
                {
                    request.assetBundle.Unload(false);
                }
            }
            else
            {
                request.completed += op =>
                {
                    if (op is AssetBundleCreateRequest completedRequest && completedRequest.assetBundle != null)
                    {
                        completedRequest.assetBundle.Unload(false);
                    }
                };
            }
            throw;
        }

        AssetBundle loadedAssetBundle = request.assetBundle;
        if (loadedAssetBundle == null)
        {
            Debug.LogError("에셋 번들 로드에 실패하였습니다.");
            return;
        }

        try
        {
            // 번들 내에 저장된 모든 에셋 이름 가져오기
            string[] allAssetNames = loadedAssetBundle.GetAllAssetNames();

            Debug.Log($"Find {allAssetNames.Length} Assets");

            // 각 에셋을 반복문으로 로드
            foreach (string assetName in allAssetNames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Debug.Log($"Load: {assetName}");

                GameObject asset = loadedAssetBundle.LoadAsset<GameObject>(assetName);
                if (asset != null)
                {
                    // 새로운 오브젝트를 캐시에 등록
                    SetNewAssetInCache(key, asset);
                }
                else
                {
                    Debug.Log($"Load falied: {assetName}");
                }
            }
        }
        finally
        {
            loadedAssetBundle.Unload(false);
        }
    }

    private void SetNewAssetInCache(string key, GameObject newObject)
    {
        if (newObject == null)
        {
            return;
        }

        switch (key)
        {
            case "Model":
                if (modelDict.TryGetValue(newObject.name, out GameObject existing) && existing != null)
                {
                    Debug.Log($"Cache new Data {existing.name} -> {newObject.name}");
                }
                else
                {
                    Debug.Log($"Cache new Data {newObject.name}");
                }
                modelDict[newObject.name] = newObject;
                break;
        }
    }

    /// <summary>
    /// Addressable 키를 통해 데이터를 비동기로 불러오고 캐시 딕셔너리를 구성합니다.
    /// </summary>
    private async UniTask<(IList<T> list, Dictionary<string, T> dict)> LoadAndCacheFromAddressableDataAsync<T>(string key, CancellationToken cancellationToken) where T : ScriptableObject, IIdentifiable
    {
        AsyncOperationHandle<IList<T>> handle = Addressables.LoadAssetsAsync<T>(key, null);
        try
        {
            IList<T> list = await handle.ToUniTask(cancellationToken: cancellationToken, autoReleaseWhenCanceled: true);
            Dictionary<string, T> dict = new Dictionary<string, T>();

            if (list != null)
            {
                // Dictionary에 데이터 저장
                foreach (var item in list)
                {
                    if (item != null && !dict.ContainsKey(item.ID))
                    {
                        dict[item.ID] = item;
                    }
                }
            }

            Debug.Log($"{key}, {dict.Count} item Load Complete");
            return (list, dict);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.LogError($"{typeof(T).Name} Addressables 로드 실패: {ex.Message}");
            return (null, new Dictionary<string, T>());
        }
    }

    /// <summary>
    /// Addressable 키를 통해 오브젝트를 비동기로 불러오고 캐시 딕셔너리를 구성합니다.
    /// </summary>
    private async UniTask<(IList<GameObject> list, Dictionary<string, GameObject> dict)> LoadAndCacheGameObjectFromAddressableDataAsync(string key, CancellationToken cancellationToken)
    {
        AsyncOperationHandle<IList<GameObject>> handle = Addressables.LoadAssetsAsync<GameObject>(key, null);
        try
        {
            IList<GameObject> list = await handle.ToUniTask(cancellationToken: cancellationToken, autoReleaseWhenCanceled: true);
            Dictionary<string, GameObject> dict = new Dictionary<string, GameObject>();

            if (list != null)
            {
                // Dictionary에 데이터 저장
                foreach (var item in list)
                {
                    if (item != null && !dict.ContainsKey(item.name))
                    {
                        dict[item.name] = item;
                        Debug.Log($"{item.name} Load");
                    }
                }
            }

            Debug.Log($"{key}, {dict.Count} item Load Complete");
            return (list, dict);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.LogError($"{key} Addressables 로드 실패: {ex.Message}");
            return (null, new Dictionary<string, GameObject>());
        }
    }

    /// <summary>
    /// Addressable 키를 통해 텍스처를 비동기로 불러오고 스프라이트 캐시 딕셔너리를 구성합니다.
    /// </summary>
    private async UniTask<(IList<Sprite> list, Dictionary<string, Sprite> dict)> LoadAndCacheTextureFromAddressableDataAsync(string key, CancellationToken cancellationToken)
    {
        AsyncOperationHandle<IList<Texture2D>> handle = Addressables.LoadAssetsAsync<Texture2D>(key, null);
        try
        {
            IList<Texture2D> textures = await handle.ToUniTask(cancellationToken: cancellationToken, autoReleaseWhenCanceled: true);
            List<Sprite> list = new List<Sprite>();
            Dictionary<string, Sprite> dict = new Dictionary<string, Sprite>();

            if (textures != null)
            {
                foreach (var texture in textures)
                {
                    if (texture != null)
                    {
                        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                        sprite.name = texture.name;
                        list.Add(sprite);
                        dict[texture.name] = sprite;
                    }
                }
            }

            Debug.Log($"{key}, {dict.Count} item Load Complete");
            return (list, dict);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.LogError($"{key} Addressables 로드 실패: {ex.Message}");
            return (null, new Dictionary<string, Sprite>());
        }
    }


    public bool TryGetMap(string name, out MapDataSO mapData) => mapDict.TryGetValue(name, out mapData);
    public bool TryGetStageMapData(string name, out StageMapDataBundle stageMapData)
    {
        string canonical = LocationTypeRegistry.GetCanonicalKey(name);
        if (string.IsNullOrEmpty(canonical))
        {
            stageMapData = default;
            return false;
        }
        return stageMapDataDict.TryGetValue(canonical, out stageMapData);
    }
    public bool TryGetModel(string name, out GameObject model) => modelDict.TryGetValue(name, out model);
    public bool TryGetTexture(string name, out Sprite texture) => textureDict.TryGetValue(name, out texture);
    public bool TryGetUI(string name, out GameObject uiPrefab) => uiDict.TryGetValue(name, out uiPrefab);

    public bool TryGetAudio(string name, out AudioClip clip)
    {
        clip = null;
        return !string.IsNullOrEmpty(name) && audioDict != null && audioDict.TryGetValue(name, out clip) && clip != null;
    }

    private async UniTask<(IList<AudioClip> list, Dictionary<string, AudioClip> dict)> LoadAndCacheAudioClipsOptionalAsync(string key, CancellationToken cancellationToken)
    {
        bool hasLocations = false;
        var locHandle = Addressables.LoadResourceLocationsAsync(key, typeof(AudioClip));
        try
        {
            var locations = await locHandle.ToUniTask(cancellationToken: cancellationToken, autoReleaseWhenCanceled: true);
            hasLocations = locations != null && locations.Count > 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            hasLocations = false;
        }
        finally
        {
            if (locHandle.IsValid())
            {
                Addressables.Release(locHandle);
            }
        }

        if (!hasLocations)
        {
            return (null, new Dictionary<string, AudioClip>());
        }

        AsyncOperationHandle<IList<AudioClip>> handle = Addressables.LoadAssetsAsync<AudioClip>(key, null);
        try
        {
            IList<AudioClip> list = await handle.ToUniTask(cancellationToken: cancellationToken, autoReleaseWhenCanceled: true);
            if (list == null)
            {
                return (null, new Dictionary<string, AudioClip>());
            }

            Dictionary<string, AudioClip> dict = new Dictionary<string, AudioClip>();
            for (int i = 0; i < list.Count; i++)
            {
                AudioClip item = list[i];
                if (item != null && !dict.ContainsKey(item.name))
                {
                    dict[item.name] = item;
                }
            }

            Debug.Log($"{key}, {dict.Count} audio clip Load Complete");
            return (list, dict);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return (null, new Dictionary<string, AudioClip>());
        }
    }

    /// <summary>
    /// UI 프리팹을 캐시에서 즉시 반환하거나 Addressables에서 비동기로 로드하여 반환합니다.
    /// </summary>
    public async UniTask<GameObject> GetUIAsync(string addressableKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (uiDict.TryGetValue(addressableKey, out GameObject cachedPrefab) && cachedPrefab != null)
        {
            return cachedPrefab;
        }

        AsyncOperationHandle<GameObject> handle = Addressables.LoadAssetAsync<GameObject>(addressableKey);
        try
        {
            GameObject loaded = await handle.ToUniTask(cancellationToken: cancellationToken, autoReleaseWhenCanceled: true);
            if (loaded != null)
            {
                uiDict[addressableKey] = loaded;
            }
            return loaded;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.LogError($"[AssetCacheManager] Failed to load UI async: {addressableKey} ({ex.Message})");
            return null;
        }
    }
}
