using global::Standard;

namespace Snippet;

public class DeepShadowing
{
    public static void Main(string[] args)
    {
        string name = "first";
        {
            string name_1 = "second";
            {
                string name_2 = "third";
                global::System.Console.WriteLine(name_2);
            }
            global::System.Console.WriteLine(name_1);
        }
        global::System.Console.WriteLine(name);
    }

    public DeepShadowing()
    {
    }

    public static DeepShadowing __CreateDefault()
    {
        return new DeepShadowing();
    }
}
