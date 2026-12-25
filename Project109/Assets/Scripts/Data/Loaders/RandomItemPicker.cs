using System.Collections.Generic;

public class RandomItemPicker<T>
{
    private List<T> shuffledList;
    private int currentIndex = 0;
    private readonly System.Random _rng;

    public RandomItemPicker(IList<T> sourceList) : this(sourceList, null)
    {
    }

    /// <summary>
    /// 지정된 System.Random 인스턴스를 사용하여 전역 UnityEngine.Random을 오염시키지 않는 결정론적 셔플 피커를 생성합니다.
    /// </summary>
    public RandomItemPicker(IList<T> sourceList, System.Random rng)
    {
        _rng = rng;
        // 원본 리스트를 복사한 후 셔플
        shuffledList = sourceList != null ? new List<T>(sourceList) : new List<T>();
        Shuffle(shuffledList);
    }

    //셔플 알고리즘
    private void Shuffle(List<T> list)
    {
        if (_rng != null)
        {
            list.Shuffle(_rng);
        }
        else
        {
            list.Shuffle();
        }
    }

    //다음 아이템 반환 (없으면 false)
    public bool TryGetNext(out T item)
    {
        if (currentIndex < shuffledList.Count)
        {
            item = shuffledList[currentIndex];
            currentIndex++;
            return true;
        }

        item = default;
        return false;
    }

    public int Count()
    {
        return shuffledList.Count;
    }

    // 필요 시 리셋 기능
    public void Reset()
    {
        currentIndex = 0;
        Shuffle(shuffledList);
    }
}
