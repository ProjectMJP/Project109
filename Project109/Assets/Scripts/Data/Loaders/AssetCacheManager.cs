using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

public delegate IEnumerator AssetPostLoadStep(AssetCacheManager cacheManager);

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
    /// 에셋 캐시 완료 직후 순차 실행할 후속 부팅 단계(예: 모드/YAML 로딩)를 등록합니다.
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
    private Dictionary<string, StageMapDataBundle> stageMapDataDict = new Dictionary<string, StageMapDataBundle>();

    public IList<GameObject> modelList;
    private Dictionary<string, GameObject> modelDict = new Dictionary<string, GameObject>();

    public IList<Sprite> textureList;
    private Dictionary<string, Sprite> textureDict = new Dictionary<string, Sprite>();

    public IList<GameObject> uiList;
    private Dictionary<string, GameObject> uiDict = new Dictionary<string, GameObject>();

    public IList<AudioClip> audioList;
    private Dictionary<string, AudioClip> audioDict = new Dictionary<string, AudioClip>();

    private IEnumerator Start()
    {
        bool isMapLoaded = false;
        bool isModelLoaded = false;
        bool isTextureLoaded = false;
        bool isUiLoaded = false;
        bool isAudioLoaded = false;

        // 1. 맵 데이터 할당 시작
        StartCoroutine(LoadAndCacheFromAddressableData<MapDataSO>(mapKey, (list, dict) =>
        {
            mapList = list;
            mapDict = dict;

            //맵 데이터를 스테이지별로 분류하여 저장
            foreach (var mapData in list)
            {
                Debug.Log($"mapData : {mapData.stageName}");
                if (!stageMapDataDict.ContainsKey(mapData.locationType.ToString()))
                {
                    Debug.Log($"stageMapData 추가 : {mapData.locationType.ToString()}");
                    stageMapDataDict[mapData.locationType.ToString()] = new StageMapDataBundle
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
                        stageMapDataDict[mapData.locationType.ToString()].startMapDataList.Add(mapData);
                        break;
                    case EncountType.Battle:
                        stageMapDataDict[mapData.locationType.ToString()].battleMapDataList.Add(mapData);
                        break;
                    case EncountType.Elite:
                        stageMapDataDict[mapData.locationType.ToString()].eliteMapDataList.Add(mapData);
                        break;
                    case EncountType.Boss:
                        stageMapDataDict[mapData.locationType.ToString()].bossMapDataList.Add(mapData);
                        break;
                    case EncountType.Secret:
                    case EncountType.SecretBox:
                        stageMapDataDict[mapData.locationType.ToString()].secretMapDataList.Add(mapData);
                        break;
                    case EncountType.Store:
                        stageMapDataDict[mapData.locationType.ToString()].storeMapDataList.Add(mapData);
                        break;
                    case EncountType.Restore:
                        stageMapDataDict[mapData.locationType.ToString()].restoreMapDataList.Add(mapData);
                        break;
                    case EncountType.Forge:
                        stageMapDataDict[mapData.locationType.ToString()].forgeMapDataList.Add(mapData);
                        break;
                    default:
                        // 미분류 맵 데이터는 기본 전투 맵 풀에 추가하여 누락 방지
                        stageMapDataDict[mapData.locationType.ToString()].battleMapDataList.Add(mapData);
                        break;
                }
            }
            isMapLoaded = true;
        }));

        // 8. 모델링 및 오브젝트 데이터 할당 시작
        StartCoroutine(LoadAndCacheGameObjectFromAddressableData(modelKey, (list, dict) =>
        {
            modelList = list;
            modelDict = dict;
            isModelLoaded = true;
        }));

        // 9. 텍스처 데이터 할당 시작
        StartCoroutine(LoadAndCacheTextureFromAddressableData(textureKey, (list, dict) =>
        {
            textureList = list;
            textureDict = dict;
            isTextureLoaded = true;
        }));

        // 12. UI 데이터 할당 시작
        StartCoroutine(LoadAndCacheGameObjectFromAddressableData(uiKey, (list, dict) =>
        {
            uiList = list;
            uiDict = dict;
            isUiLoaded = true;
        }));

        // 13. 오디오 클립 데이터 선택적 할당 시작 (라벨이 없는 환경에서도 에러 없이 통과)
        StartCoroutine(LoadAndCacheAudioClipsOptional(audioKey, (list, dict) =>
        {
            audioList = list;
            audioDict = dict ?? new Dictionary<string, AudioClip>();
            isAudioLoaded = true;
        }));

        // 모든 비동기 작업이 병렬 완료될 때까지 대기
        float waitTimer = 0f;
        while (!(isMapLoaded &&
                 isModelLoaded &&
                 isTextureLoaded &&
                 isUiLoaded &&
                 isAudioLoaded))
        {
            waitTimer += Time.deltaTime;
            if (waitTimer >= 2f)
            {
                Debug.Log($"[AssetCacheManager] Waiting for flags: " +
                    $"Map={isMapLoaded}, " +
                    $"Model={isModelLoaded}, " +
                    $"Texture={isTextureLoaded}, " +
                    $"UI={isUiLoaded}");
                waitTimer = 0f;
            }
            yield return null;
        }

        yield return StartCoroutine(RunPostLoadStepsAndComplete());
    }

    /// <summary>
    /// 등록된 후속 부팅 단계들을 순서대로 실행한 뒤 전체 데이터 로드 완료 상태로 전환합니다.
    /// </summary>
    public IEnumerator RunPostLoadStepsAndComplete()
    {
        AssetPostLoadStep[] stepsSnapshot = _postLoadSteps.ToArray();
        for (int i = 0; i < stepsSnapshot.Length; i++)
        {
            AssetPostLoadStep step = stepsSnapshot[i];
            if (step == null)
            {
                continue;
            }

            IEnumerator routine = step(this);
            if (routine == null)
            {
                continue;
            }

            if (Application.isPlaying)
            {
                yield return StartCoroutine(routine);
            }
            else
            {
                while (routine.MoveNext())
                {
                    yield return routine.Current;
                }
            }
        }

        // 데이터 로드가 정상 완료되었음을 상태 변수로 보존합니다.
        Debug.Log("All Data Load is Complete.");
        isLoadComplete = true;
        OnAllDataLoadComplete?.Invoke(this);
    }

    public IEnumerator LoadAllAssetsFromBundle(string key, string bundlePath)
    {
        if (!File.Exists(bundlePath))
        {
            Debug.Log($"번들 파일을 찾을 수 없습니다. {bundlePath}");
            yield break;
        }

        //에셋 번들 로드
        AssetBundleCreateRequest request = AssetBundle.LoadFromFileAsync(bundlePath);
        yield return request;

        AssetBundle loadedAssetBundle = request.assetBundle;
        if (loadedAssetBundle == null)
        {
            Debug.LogError("에셋 번들 로드에 실패하였습니다.");
            yield break;
        }

        //번들 내에 저장된 모든 에셋 이름 가져오기
        string[] allAssetNames = loadedAssetBundle.GetAllAssetNames();

        Debug.Log($"Find {allAssetNames.Length} Assets");

        //각 에셋을 반복문으로 로드
        foreach (string assetName in allAssetNames)
        {
            Debug.Log($"Load: {assetName}");

            GameObject asset = loadedAssetBundle.LoadAsset<GameObject>(assetName);
            if (asset != null)
            {
                //새로운 오브젝트를 캐시에 등록
                SetNewAssetInCache(key, asset);
            }
            else
            {
                Debug.Log($"Load falied: {assetName}");
            }
        }

        loadedAssetBundle.Unload(false);
    }

    private void SetNewAssetInCache(string key, GameObject newObject)
    {
        switch (key)
        {
            case "Model":
                Debug.Log($"Cache new Data {modelDict[newObject.name].name} -> {newObject.name}");
                modelDict[newObject.name] = newObject;
                break;
        }
    }

    /// <summary>
    /// Addressable 키를 통해 데이터를 비동기로 불러오고 후처리 실행
    /// </summary>
    IEnumerator LoadAndCacheFromAddressableData<T>(string key, Action<IList<T>, Dictionary<string, T>> onLoaded) where T : ScriptableObject, IIdentifiable
    {
        AsyncOperationHandle<IList<T>> handle = Addressables.LoadAssetsAsync<T>(key, null);

        yield return handle;

        if (handle.Status == AsyncOperationStatus.Succeeded)
        {
            //불러온 데이터 저장
            var list = handle.Result;
            var dict = new Dictionary<string, T>();

            //Dictionary에 데이터 저장
            foreach (var item in list)
            {
                if (!dict.ContainsKey(item.ID))
                {
                    dict[item.ID] = item;
                    //Debug.Log($"{item.ID} Load");
                }
            }

            Debug.Log($"{key}, {dict.Count} item Load Complete");
            //저장된 데이터 반환
            onLoaded?.Invoke(list, dict);
        }
        else
        {
            Debug.LogError($"{typeof(T).Name} Addressables 로드 실패");
            onLoaded?.Invoke(null, null);
        }
    }

    /// <summary>
    /// Addressable 키를 통해 오브젝트를 비동기로 불러오고 후처리 실행
    /// </summary>
    IEnumerator LoadAndCacheGameObjectFromAddressableData(string key, Action<IList<GameObject>, Dictionary<string, GameObject>> onLoaded)
    {
        AsyncOperationHandle<IList<GameObject>> handle = Addressables.LoadAssetsAsync<GameObject>(key, null);

        yield return handle;

        if (handle.Status == AsyncOperationStatus.Succeeded)
        {
            //불러온 데이터 저장
            var list = handle.Result;
            var dict = new Dictionary<string, GameObject>();

            //Dictionary에 데이터 저장
            foreach (var item in list)
            {
                if (!dict.ContainsKey(item.name))
                {
                    dict[item.name] = item;
                    Debug.Log($"{item.name} Load");
                }
            }

            Debug.Log($"{key}, {dict.Count} item Load Complete");
            //저장된 데이터 반환
            onLoaded?.Invoke(list, dict);
        }
        else
        {
            Debug.LogError($"{key} Addressables 로드 실패");
            onLoaded?.Invoke(null, null);
        }
    }

    /// <summary>
    /// Addressable 키를 통해 텍스처를 비동기로 불러오고 후처리 실행
    /// </summary>
    IEnumerator LoadAndCacheTextureFromAddressableData(string key, Action<IList<Sprite>, Dictionary<string, Sprite>> onLoaded)
    {
        AsyncOperationHandle<IList<Texture2D>> handle = Addressables.LoadAssetsAsync<Texture2D>(key, null);

        yield return handle;

        if (handle.Status == AsyncOperationStatus.Succeeded)
        {
            var list = new List<Sprite>();
            var dict = new Dictionary<string, Sprite>();

            foreach (var texture in handle.Result)
            {
                if (texture != null)
                {
                    Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                    sprite.name = texture.name;
                    list.Add(sprite);
                    dict[texture.name] = sprite;
                }
            }

            Debug.Log($"{key}, {dict.Count} item Load Complete");
            //저장된 데이터 반환
            onLoaded?.Invoke(list, dict);
        }
        else
        {
            Debug.LogError($"{key} Addressables 로드 실패");
            onLoaded?.Invoke(null, null);
        }
    }


    public bool TryGetMap(string name, out MapDataSO mapData) => mapDict.TryGetValue(name, out mapData);
    public bool TryGetStageMapData(string name, out StageMapDataBundle stageMapData) => stageMapDataDict.TryGetValue(name, out stageMapData);
    public bool TryGetModel(string name, out GameObject model) => modelDict.TryGetValue(name, out model);
    public bool TryGetTexture(string name, out Sprite texture) => textureDict.TryGetValue(name, out texture);
    public bool TryGetUI(string name, out GameObject uiPrefab) => uiDict.TryGetValue(name, out uiPrefab);

    public bool TryGetAudio(string name, out AudioClip clip)
    {
        clip = null;
        return !string.IsNullOrEmpty(name) && audioDict != null && audioDict.TryGetValue(name, out clip) && clip != null;
    }

    private IEnumerator LoadAndCacheAudioClipsOptional(string key, Action<IList<AudioClip>, Dictionary<string, AudioClip>> onLoaded)
    {
        var locHandle = Addressables.LoadResourceLocationsAsync(key, typeof(AudioClip));
        yield return locHandle;

        bool hasLocations = locHandle.Status == AsyncOperationStatus.Succeeded &&
                            locHandle.Result != null &&
                            locHandle.Result.Count > 0;
        Addressables.Release(locHandle);

        if (!hasLocations)
        {
            onLoaded?.Invoke(null, new Dictionary<string, AudioClip>());
            yield break;
        }

        AsyncOperationHandle<IList<AudioClip>> handle = Addressables.LoadAssetsAsync<AudioClip>(key, null);
        yield return handle;

        if (handle.Status == AsyncOperationStatus.Succeeded && handle.Result != null)
        {
            IList<AudioClip> list = handle.Result;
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
            onLoaded?.Invoke(list, dict);
        }
        else
        {
            onLoaded?.Invoke(null, new Dictionary<string, AudioClip>());
        }
    }

    public System.Collections.IEnumerator GetUIAsyncCoroutine(string addressableKey, Action<GameObject> onLoaded)
    {
        if (uiDict.TryGetValue(addressableKey, out GameObject cachedPrefab))
        {
            onLoaded?.Invoke(cachedPrefab);
            yield break;
        }

        AsyncOperationHandle<GameObject> handle = Addressables.LoadAssetAsync<GameObject>(addressableKey);
        yield return handle;
        
        if (handle.Status == AsyncOperationStatus.Succeeded)
        {
            uiDict[addressableKey] = handle.Result;
            onLoaded?.Invoke(handle.Result);
        }
        else
        {
            Debug.LogError($"[AssetCacheManager] Failed to load UI async: {addressableKey}");
            onLoaded?.Invoke(null);
        }
    }
}
