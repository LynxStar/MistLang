#nullable enable annotations
using Console = System.Console;
namespace OptionalValues;
public class Program
{
    public static void Main()
    {
        string label = "https";
        string name = label;
        string missing = default(string);
        System.Nullable<int> t1;
        if ((name is not null))
        {
            t1 = new System.Nullable<int>(name.Length);
        }
        else
        {
            t1 = default(System.Nullable<int>);
        }
        System.Nullable<int> length = t1;
        Console.WriteLine(MistText.Format(((object)(length.HasValue ? length.Value : 0))));
        System.Nullable<int> t10;
        if ((missing is not null))
        {
            t10 = new System.Nullable<int>(missing.Length);
        }
        else
        {
            t10 = default(System.Nullable<int>);
        }
        Console.WriteLine(MistText.Format(((object)(t10.HasValue ? t10.Value : 0))));
    }
}
