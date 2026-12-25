using Standard;

namespace OptionalValues;

public class Program
{
    public static void Main()
    {
        string? label = "https";
        string? name = label;
        string? missing = null;
        int? length = name?.Length;
        System.Console.WriteLine((length ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture));
        System.Console.WriteLine((missing?.Length ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
