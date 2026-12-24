#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// 카드 [170] QualitySettings PC 품질 레벨 VSync 활성화 자동 적용 유틸리티.
/// </summary>
public static class ApplyCard170QualitySettings
{
    public static void Run()
    {
        Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
        if (assets == null || assets.Length == 0)
        {
            Debug.LogError("[ApplyCard170QualitySettings] QualitySettings.asset을 로드할 수 없습니다.");
            return;
        }

        SerializedObject so = new SerializedObject(assets[0]);
        SerializedProperty qualitySettings = so.FindProperty("m_QualitySettings");
        if (qualitySettings == null || !qualitySettings.isArray)
        {
            Debug.LogError("[ApplyCard170QualitySettings] m_QualitySettings 프로퍼티를 찾을 수 없습니다.");
            return;
        }

        bool updated = false;
        for (int i = 0; i < qualitySettings.arraySize; i++)
        {
            SerializedProperty entry = qualitySettings.GetArrayElementAtIndex(i);
            SerializedProperty nameProp = entry.FindPropertyRelative("name");
            SerializedProperty vSyncProp = entry.FindPropertyRelative("vSyncCount");
            if (nameProp != null && vSyncProp != null && nameProp.stringValue == "PC")
            {
                if (vSyncProp.intValue != 1)
                {
                    vSyncProp.intValue = 1;
                    updated = true;
                }
                Debug.Log($"[ApplyCard170QualitySettings] PC (index={i}) vSyncCount = {vSyncProp.intValue}");
            }
        }

        if (updated)
        {
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }
    }
}
#endif
