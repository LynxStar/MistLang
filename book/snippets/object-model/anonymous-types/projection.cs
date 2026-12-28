#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        string city = "Portland";
        int population = 650000;
        object info = new { city = city, population = population };
        object t3 = info;
        string t4 = ((string)t3.GetType().GetProperty("city").GetValue(t3));
        object t5 = info;
        string t7 = MistText.Format(((int)t5.GetType().GetProperty("population").GetValue(t5)));
        Console.WriteLine(((("city=" + t4) + " population=") + t7));
        object lang = new { Name = "Mist", Version = 1 };
        object t11 = lang;
        object projected = new { Name = ((string)t11.GetType().GetProperty("Name").GetValue(t11)) };
        object t13 = projected;
        Console.WriteLine(("projected.Name=" + ((string)t13.GetType().GetProperty("Name").GetValue(t13))));
    }
}
