namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class InternedWalk
{
    private readonly int count;
    private readonly Func<int, bool> isVisible;
    private int next;

    public InternedWalk(int count, Func<int, bool> isVisible)
    {
        this.count = count;
        this.isVisible = isVisible;
    }

    public int? Next()
    {
        while(next < count)
        {
            var index = next++;
            if(isVisible(index))
            {
                return index;
            }
        }

        return null;
    }

    public static int CountOf(int count, Func<int, bool> isVisible)
    {
        var visible = 0;
        for(var i = 0; i < count; i++)
        {
            if(isVisible(i))
            {
                visible++;
            }
        }

        return visible;
    }
}