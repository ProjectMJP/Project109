using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

/// <summary>
/// 은신처 6거점(던전 출격 문, 무기 진열대, 기록 보관소, 마녀·기억의 제단, 인도자, 고행자)의
/// 프리팹·Addressables(Map_Prefabs / Model)·Map_Hideout.asset 배치를 정합화하는 에디터 도구입니다.
/// </summary>
public static class SetupHideoutHubsAssets
{
    private const string MemoryAltarPrefabPath = "Assets/Prefab/Map/Object/Hideout_MemoryAltar.prefab";
    private const string GuideNpcPrefabPath = "Assets/Prefab/Map/Object/Hideout_GuideNpc.prefab";
    private const string AsceticNpcPrefabPath = "Assets/Prefab/Map/Object/Hideout_AsceticNpc.prefab";
    private const string HideoutMapAssetPath = "Assets/SO/Maps/Map_Hideout.asset";

    [MenuItem("Tools/Hideout/Setup Hideout 6 Hubs Assets")]
    public static string SetupAll()
    {
        // 1. Hideout_MemoryAltar.prefab 라벨을 통합 거점("마녀 · 기억의 제단")으로 갱신
        UpdateExistingFacilityPrefab(MemoryAltarPrefabPath, HideoutFacilityType.MemoryAltar, "마녀 · 기억의 제단");

        // 2. 독립 NPC 2종(인도자 / 고행자) 플레이스홀더 프리팹 생성·갱신
        CreateOrUpdateNpcPrefabFromTemplate(MemoryAltarPrefabPath, GuideNpcPrefabPath, HideoutFacilityType.GuideNpc, "인도자");
        CreateOrUpdateNpcPrefabFromTemplate(MemoryAltarPrefabPath, AsceticNpcPrefabPath, HideoutFacilityType.AsceticNpc, "고행자");

        // 3. Addressables Map_Prefabs 그룹에 "Model" 라벨로 등록
        RegisterModelAddressable(GuideNpcPrefabPath, "Hideout_GuideNpc");
        RegisterModelAddressable(AsceticNpcPrefabPath, "Hideout_AsceticNpc");

        // 4. Map_Hideout.asset에 인도자(2, 6) 및 고행자(2, 2) 배치 반영
        UpdateHideoutMapPlacements();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary = "[SetupHideoutHubsAssets] 은신처 6거점 프리팹·Addressables·Map_Hideout.asset 정합화 완료";
        Debug.Log(summary);
        return summary;
    }

    private static void UpdateExistingFacilityPrefab(string prefabPath, HideoutFacilityType type, string labelText)
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        if (contents == null)
        {
            Debug.LogError($"[SetupHideoutHubsAssets] 프리팹을 열 수 없습니다: {prefabPath}");
            return;
        }

        try
        {
            ApplyFacilityMetadata(contents, type, labelText);
            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void CreateOrUpdateNpcPrefabFromTemplate(
        string templatePath,
        string targetPath,
        HideoutFacilityType type,
        string labelText)
    {
        GameObject template = AssetDatabase.LoadAssetAtPath<GameObject>(templatePath);
        if (template == null)
        {
            Debug.LogError($"[SetupHideoutHubsAssets] 템플릿 프리팹을 찾을 수 없습니다: {templatePath}");
            return;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(template);
        try
        {
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.name = System.IO.Path.GetFileNameWithoutExtension(targetPath);
            ApplyFacilityMetadata(instance, type, labelText);
            PrefabUtility.SaveAsPrefabAsset(instance, targetPath);
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    private static void ApplyFacilityMetadata(GameObject root, HideoutFacilityType type, string labelText)
    {
        int npcLayer = LayerMask.NameToLayer("NPC");
        if (npcLayer != -1)
        {
            root.layer = npcLayer;
        }

        HideoutFacilityObject facility = root.GetComponent<HideoutFacilityObject>();
        if (facility != null)
        {
            SerializedObject so = new SerializedObject(facility);
            SerializedProperty typeProp = so.FindProperty("_facilityType");
            if (typeProp != null) typeProp.enumValueIndex = (int)type;
            SerializedProperty labelProp = so.FindProperty("_labelText");
            if (labelProp != null) labelProp.stringValue = labelText;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i] != null)
            {
                texts[i].text = labelText;
            }
        }
    }

    private static void RegisterModelAddressable(string assetPath, string address)
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings == null)
        {
            Debug.LogError("[SetupHideoutHubsAssets] AddressableAssetSettings를 찾을 수 없습니다.");
            return;
        }

        AddressableAssetGroup group = settings.FindGroup("Map_Prefabs");
        if (group == null)
        {
            group = settings.DefaultGroup;
        }
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid))
        {
            Debug.LogError($"[SetupHideoutHubsAssets] GUID를 찾을 수 없습니다: {assetPath}");
            return;
        }

        AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, group, readOnly: false, postEvent: false);
        entry.address = address;
        entry.SetLabel("Model", true, true);
        EditorUtility.SetDirty(group);
        EditorUtility.SetDirty(settings);
    }

    private static void UpdateHideoutMapPlacements()
    {
        MapDataSO hideoutMap = AssetDatabase.LoadAssetAtPath<MapDataSO>(HideoutMapAssetPath);
        if (hideoutMap == null || hideoutMap.cells == null)
        {
            Debug.LogError($"[SetupHideoutHubsAssets] Map_Hideout.asset을 찾을 수 없습니다: {HideoutMapAssetPath}");
            return;
        }

        bool placedGuide = false;
        bool placedAscetic = false;

        for (int i = 0; i < hideoutMap.cells.Count; i++)
        {
            CellData cell = hideoutMap.cells[i];
            if (cell == null) continue;

            if (cell.position == new Vector2Int(2, 6))
            {
                cell.objectID = "Hideout_GuideNpc";
                placedGuide = true;
            }
            else if (cell.position == new Vector2Int(2, 2))
            {
                cell.objectID = "Hideout_AsceticNpc";
                placedAscetic = true;
            }
        }

        if (!placedGuide || !placedAscetic)
        {
            Debug.LogWarning($"[SetupHideoutHubsAssets] 일부 은신처 NPC 셀 배치 실패 (Guide={placedGuide}, Ascetic={placedAscetic})");
        }

        EditorUtility.SetDirty(hideoutMap);
    }
}
