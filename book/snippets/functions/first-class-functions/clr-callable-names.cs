#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        System.Func<int, int> increment = (int x) =>
        {
            return (x + 1);
        };
        System.Func<int> answer = () =>
        {
            return 42;
        };
        System.Action<int> print = (int x) =>
        {
            Console.WriteLine(MistText.Format(((object)x)));
        };
        System.Action done = () =>
        {
            Console.WriteLine("done");
        };
        print(increment(1));
        print(answer());
        done();
    }
}
