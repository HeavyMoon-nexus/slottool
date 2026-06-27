using Mutagen.Bethesda.Skyrim;

namespace SlotTool;

// BipedObjectFlag(bit) <-> スロット番号(30 + bitIndex) の相互変換。
public static class SlotFlags
{
    public static List<int> ToSlotList(BipedObjectFlag? flags)
    {
        var list = new List<int>();
        if (flags is null) return list;
        uint v = (uint)flags.Value;
        for (int i = 0; i < 32; i++)
            if ((v & (1u << i)) != 0) list.Add(30 + i);
        return list;
    }

    public static BipedObjectFlag FromSlotList(IEnumerable<int> slots)
    {
        uint v = 0;
        foreach (var s in slots)
            if (s >= 30 && s <= 61) v |= 1u << (s - 30);
        return (BipedObjectFlag)v;
    }
}
