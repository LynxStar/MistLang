namespace Mist.Common.Source;

public static class SeedNode
{
    public static T Absent<T>() where T : class
    {
        return null!;
    }
}