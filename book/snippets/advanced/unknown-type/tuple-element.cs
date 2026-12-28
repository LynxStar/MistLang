#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.ValueTuple<int, Greeter> t2 = new System.ValueTuple<int, Greeter>(1, new Greeter("Mist"));
        System.ValueTuple<int, object> envelope = new System.ValueTuple<int, object>(t2.Item1, ((object)t2.Item2));
        Console.WriteLine(("tag=" + MistText.Format(envelope.Item1)));
        Greeter g = default(Greeter);
        {
            object t9 = envelope.Item2;
            bool t10 = (((object)t9) is Greeter);
            if (t10)
            {
                g = ((Greeter)((object)t9));
                Console.WriteLine(("payload: " + g.Greet()));
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Greeter
{
    public string Name;
    public Greeter(string name)
    {
        this.Name = name;
    }
    public string Greet()
    {
        return ("Hello from " + this.Name);
    }
}
