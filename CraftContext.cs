namespace CraftPivot;

internal readonly record struct Preview(uint Id, string Name, int Difficulty, int Quality, int Durability, bool Cosmic);

internal sealed class CraftContext
{
    internal Preview? Selection { get; private set; }
    internal bool Live { get; private set; }
    internal bool Dismissed { get; set; }
    private long graceUntil;
    public void Update(Preview? selection, bool live, long now)
    {
        if (live && !Live || selection != null && Selection?.Id != selection?.Id) Dismissed = false;
        if (!live && selection == null && Selection != null && !Dismissed) graceUntil = now + 1200;
        if (live || selection != null) graceUntil = 0;
        Live = live;
        Selection = live ? null : selection;
    }
    internal bool Show(long now) => !Dismissed && (Live || Selection != null || now < graceUntil);
}

internal readonly record struct MissionActions(int Miracle, int Steady)
{
    internal static MissionActions From(ushort mission, uint first, int count1, uint second, int count2)
    {
        if (mission == 0) return default;
        int Count(uint id) => first == id ? count1 : second == id ? count2 : 0;
        return new(Count(41269), Count(46843));
    }
}
