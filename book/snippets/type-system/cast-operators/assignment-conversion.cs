using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Celsius boiling = new global::Snippet.Celsius(100.0);
        global::Snippet.Fahrenheit boilingF = ((global::Snippet.Fahrenheit)(boiling));
        global::System.Console.WriteLine(boilingF.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
