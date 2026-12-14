using global::Standard;
using global::System;
using global::System.ComponentModel.DataAnnotations;

namespace Snippet;

internal class Validator
{
    [global::System.ComponentModel.DataAnnotations.RangeAttribute(1, 100)]
    public int Score;
    [global::System.ComponentModel.DataAnnotations.DisplayAttribute(Name = "User Score")]
    public int DisplayScore;

    [global::System.ObsoleteAttribute("use ValidateV2", true)]
    public void Validate()
    {
        global::System.Console.WriteLine("Validating");
    }

    public Validator()
    {
        this.Score = default(int);
        this.DisplayScore = default(int);
    }

    public static Validator __CreateDefault()
    {
        return new Validator();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Validator v = new global::Snippet.Validator();
        global::System.Console.WriteLine($"Score field exists: true");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
