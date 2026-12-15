using Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        Celsius body = new Celsius(37.0);
        Kelvin bodyK = ((Kelvin)(body));
        System.Console.WriteLine(bodyK.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
