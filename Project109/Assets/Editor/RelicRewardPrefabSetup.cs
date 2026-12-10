using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// RelicRewardCanvas.prefab에 RelicRewardPanel 컴포넌트와 직렬화 슬롯을 Unity 엔진 직렬화로 연결하는 에디터 유틸리티입니다.
/// </summary>
public static class RelicRewardPrefabSetup
{
    private const string PrefabPath = "Assets/Prefab/UI/Relic/RelicRewardCanvas.prefab";

    [MenuItem("Project109/Tools/UI/Wire RelicRewardCanvas Prefab")]
    public static void WireRelicRewardCanvasPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root == null)
        {
            Debug.LogError($"[RelicRewardPrefabSetup] 프리팹을 로드할 수 없습니다: {PrefabPath}");
            return;
        }

        try
        {
            RelicRewardPanel panel = root.GetComponent<RelicRewardPanel>();
            if (panel == null)
            {
                panel = root.AddComponent<RelicRewardPanel>();
            }

            Transform relicsRoot = root.transform.Find("Relics");
            Transform closeBtnTransform = root.transform.Find("CloseUI Button");
            Transform titleTransform = root.transform.Find("Text (TMP)");

            Button closeBtn = closeBtnTransform != null ? closeBtnTransform.GetComponent<Button>() : null;
            TextMeshProUGUI titleTmp = titleTransform != null ? titleTransform.GetComponent<TextMeshProUGUI>() : null;

            // 기존 persistent SetActive(false) 리스너 제거 (UIManager UI 스택 경유 Close() 사용)
            if (closeBtn != null)
            {
                int persistentCount = closeBtn.onClick.GetPersistentEventCount();
                for (int i = persistentCount - 1; i >= 0; i--)
                {
                    UnityEventTools.RemovePersistentListener(closeBtn.onClick, i);
                }
            }

            SerializedObject so = new SerializedObject(panel);
            SerializedProperty layerProp = so.FindProperty("uiLayerType");
            if (layerProp != null) layerProp.enumValueIndex = (int)UILayerType.Popup;

            SerializedProperty blockProp = so.FindProperty("blockWorldInput");
            if (blockProp != null) blockProp.boolValue = true;

            SerializedProperty spawnProp = so.FindProperty("relicSpawnTransform");
            if (spawnProp != null) spawnProp.objectReferenceValue = relicsRoot;

            SerializedProperty closeProp = so.FindProperty("closeButton");
            if (closeProp != null) closeProp.objectReferenceValue = closeBtn;

            SerializedProperty titleProp = so.FindProperty("titleText");
            if (titleProp != null) titleProp.objectReferenceValue = titleTmp;

            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Debug.Log($"[RelicRewardPrefabSetup] {PrefabPath}에 RelicRewardPanel 직렬화 바인딩을 완료했습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
