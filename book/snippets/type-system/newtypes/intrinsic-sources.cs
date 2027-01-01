#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        UserId first = ((UserId)41);
        int t1 = ((int)first);
        UserId t2 = ((UserId)1);
        UserId next = ((UserId)(t1 + ((int)t2)));
        int raw = ((int)next);
        object boxed = ((object)next);
        string t6 = MistText.Format(((int)next));
        string t8 = MistText.Format(next.Value);
        string t10 = MistText.Format(next.IsEven());
        string t11 = MistText.Format(raw);
        Console.WriteLine(((((((("next=" + t6) + " value=") + t8) + " even=") + t10) + " raw=") + t11));
        string t21 = MistText.Format((((object)boxed) is UserId));
        string t24 = MistText.Format((((object)boxed) is int));
        Console.WriteLine(((("is UserId=" + t21) + " is int=") + t24));
    }
}
