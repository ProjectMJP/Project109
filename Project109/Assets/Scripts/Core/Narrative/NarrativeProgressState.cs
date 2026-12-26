using System;
using System.Collections.Generic;

/// <summary>
/// 저장형 서사 플래그의 값 타입입니다.
/// </summary>
public enum NarrativeFlagValueType
{
    Bool = 0,
    Int = 1
}

/// <summary>
/// 저장형 서사 진행도 플래그 및 대화 열람 이력의 읽기 전용 계약입니다.
/// </summary>
public interface INarrativeFlagReader
{
    bool GetBoolFlag(string flagId, bool defaultValue = false);
    int GetIntFlag(string flagId, int defaultValue = 0);
    bool HasFlag(string flagId);
    bool HasSeenDialogue(string dialogueId);
}

/// <summary>
/// 저장형 서사 진행도 플래그 및 대화 열람 이력의 읽기/쓰기 계약입니다.
/// </summary>
public interface INarrativeFlagStore : INarrativeFlagReader
{
    void SetBoolFlag(string flagId, bool value = true);
    void SetIntFlag(string flagId, int value);
    int AddIntFlag(string flagId, int delta = 1, int defaultValue = 0);
    bool MarkDialogueSeen(string dialogueId);
}

/// <summary>
/// JsonUtility 직렬화 호환 저장형 플래그 엔트리 DTO입니다.
/// </summary>
[Serializable]
public class FlagSaveEntry
{
    public string flagId;
    public NarrativeFlagValueType valueType = NarrativeFlagValueType.Bool;
    public bool boolValue;
    public int intValue;
}

/// <summary>
/// 세이브 슬롯별 영구 서사 진행도(저장형 불리언/정수 카운터 플래그 + 대화 열람 이력)를 보관하는 순수 C# 상태 모델입니다.
/// 기존 unlockedLoreKeys(도감/로어 해금 전용)와 역할을 완전히 분리합니다.
/// </summary>
public sealed class NarrativeProgressState : INarrativeFlagStore
{
    private readonly Dictionary<string, bool> _boolFlags = new Dictionary<string, bool>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _intFlags = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly HashSet<string> _seenDialogueIds = new HashSet<string>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, bool> BoolFlags => _boolFlags;
    public IReadOnlyDictionary<string, int> IntFlags => _intFlags;
    public IReadOnlyCollection<string> SeenDialogueIds => _seenDialogueIds;

    public bool GetBoolFlag(string flagId, bool defaultValue = false)
    {
        if (string.IsNullOrWhiteSpace(flagId))
        {
            return defaultValue;
        }

        string key = flagId.Trim();
        if (_boolFlags.TryGetValue(key, out bool bVal))
        {
            return bVal;
        }

        if (_intFlags.TryGetValue(key, out int iVal))
        {
            return iVal != 0;
        }

        return defaultValue;
    }

    public int GetIntFlag(string flagId, int defaultValue = 0)
    {
        if (string.IsNullOrWhiteSpace(flagId))
        {
            return defaultValue;
        }

        string key = flagId.Trim();
        if (_intFlags.TryGetValue(key, out int iVal))
        {
            return iVal;
        }

        if (_boolFlags.TryGetValue(key, out bool bVal))
        {
            return bVal ? 1 : 0;
        }

        return defaultValue;
    }

    public bool HasFlag(string flagId)
    {
        if (string.IsNullOrWhiteSpace(flagId))
        {
            return false;
        }

        string key = flagId.Trim();
        return _boolFlags.ContainsKey(key) || _intFlags.ContainsKey(key);
    }

    public void SetBoolFlag(string flagId, bool value = true)
    {
        if (string.IsNullOrWhiteSpace(flagId))
        {
            return;
        }

        string key = flagId.Trim();
        _intFlags.Remove(key);
        _boolFlags[key] = value;
    }

    public void SetIntFlag(string flagId, int value)
    {
        if (string.IsNullOrWhiteSpace(flagId))
        {
            return;
        }

        string key = flagId.Trim();
        _boolFlags.Remove(key);
        _intFlags[key] = value;
    }

    public int AddIntFlag(string flagId, int delta = 1, int defaultValue = 0)
    {
        if (string.IsNullOrWhiteSpace(flagId))
        {
            return 0;
        }

        string key = flagId.Trim();
        int next = GetIntFlag(key, defaultValue) + delta;
        SetIntFlag(key, next);
        return next;
    }

    public bool HasSeenDialogue(string dialogueId)
    {
        if (string.IsNullOrWhiteSpace(dialogueId))
        {
            return false;
        }

        return _seenDialogueIds.Contains(dialogueId.Trim());
    }

    public bool MarkDialogueSeen(string dialogueId)
    {
        if (string.IsNullOrWhiteSpace(dialogueId))
        {
            return false;
        }

        return _seenDialogueIds.Add(dialogueId.Trim());
    }

    public bool UnmarkDialogueSeen(string dialogueId)
    {
        if (string.IsNullOrWhiteSpace(dialogueId))
        {
            return false;
        }

        return _seenDialogueIds.Remove(dialogueId.Trim());
    }

    public void Clear()
    {
        _boolFlags.Clear();
        _intFlags.Clear();
        _seenDialogueIds.Clear();
    }

    public NarrativeProgressState Clone()
    {
        var copy = new NarrativeProgressState();
        foreach (var kvp in _boolFlags)
        {
            copy._boolFlags[kvp.Key] = kvp.Value;
        }
        foreach (var kvp in _intFlags)
        {
            copy._intFlags[kvp.Key] = kvp.Value;
        }
        foreach (string seen in _seenDialogueIds)
        {
            copy._seenDialogueIds.Add(seen);
        }
        return copy;
    }

    public List<FlagSaveEntry> ExportFlagEntries()
    {
        var entries = new List<FlagSaveEntry>(_boolFlags.Count + _intFlags.Count);

        var boolKeys = new List<string>(_boolFlags.Keys);
        boolKeys.Sort(StringComparer.Ordinal);
        for (int i = 0; i < boolKeys.Count; i++)
        {
            string key = boolKeys[i];
            entries.Add(new FlagSaveEntry
            {
                flagId = key,
                valueType = NarrativeFlagValueType.Bool,
                boolValue = _boolFlags[key],
                intValue = 0
            });
        }

        var intKeys = new List<string>(_intFlags.Keys);
        intKeys.Sort(StringComparer.Ordinal);
        for (int i = 0; i < intKeys.Count; i++)
        {
            string key = intKeys[i];
            entries.Add(new FlagSaveEntry
            {
                flagId = key,
                valueType = NarrativeFlagValueType.Int,
                boolValue = false,
                intValue = _intFlags[key]
            });
        }

        return entries;
    }

    public List<string> ExportSeenDialogueIds()
    {
        var list = new List<string>(_seenDialogueIds);
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    public void RestoreFromSave(IReadOnlyList<FlagSaveEntry> savedFlags, IReadOnlyList<string> savedSeenDialogueIds)
    {
        Clear();

        if (savedFlags != null)
        {
            for (int i = 0; i < savedFlags.Count; i++)
            {
                FlagSaveEntry entry = savedFlags[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.flagId))
                {
                    continue;
                }

                if (entry.valueType == NarrativeFlagValueType.Int)
                {
                    SetIntFlag(entry.flagId, entry.intValue);
                }
                else
                {
                    SetBoolFlag(entry.flagId, entry.boolValue);
                }
            }
        }

        if (savedSeenDialogueIds != null)
        {
            for (int i = 0; i < savedSeenDialogueIds.Count; i++)
            {
                string dlgId = savedSeenDialogueIds[i];
                if (!string.IsNullOrWhiteSpace(dlgId))
                {
                    _seenDialogueIds.Add(dlgId.Trim());
                }
            }
        }
    }

    public static List<FlagSaveEntry> CloneSaveEntries(IReadOnlyList<FlagSaveEntry> source)
    {
        var copy = new List<FlagSaveEntry>();
        if (source == null)
        {
            return copy;
        }

        for (int i = 0; i < source.Count; i++)
        {
            FlagSaveEntry entry = source[i];
            if (entry == null || string.IsNullOrWhiteSpace(entry.flagId))
            {
                continue;
            }

            copy.Add(new FlagSaveEntry
            {
                flagId = entry.flagId.Trim(),
                valueType = entry.valueType,
                boolValue = entry.boolValue,
                intValue = entry.intValue
            });
        }

        return copy;
    }
}
