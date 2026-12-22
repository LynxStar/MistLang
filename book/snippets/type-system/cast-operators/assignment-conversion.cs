using Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        Celsius boiling = new Celsius(100.0);
        Fahrenheit boilingF = ((Fahrenheit)(boiling));
        System.Console.WriteLine(boilingF.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
