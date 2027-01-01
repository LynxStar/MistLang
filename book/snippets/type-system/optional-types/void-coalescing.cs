#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Nullable<int> hasValue = new System.Nullable<int>(10);
        System.Nullable<int> noValue = default(System.Nullable<int>);
        int result1 = (hasValue.HasValue ? hasValue.Value : 0);
        int result2 = (noValue.HasValue ? noValue.Value : 42);
        Console.WriteLine(("hasValue ?? 0=" + MistText.Format(result1)));
        Console.WriteLine(("noValue ?? 42=" + MistText.Format(result2)));
    }
}
