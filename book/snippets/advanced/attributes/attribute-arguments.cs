#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Validator v = new Validator();
        Console.WriteLine("Score field exists: true");
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Validator
{
    [System.ComponentModel.DataAnnotations.RangeAttribute(1, 100)]
    public int Score;
    [System.ComponentModel.DataAnnotations.DisplayAttribute(Name = "User Score")]
    public int DisplayScore;
    [System.ObsoleteAttribute("use ValidateV2", true)]
    public void Validate()
    {
        Console.WriteLine("Validating");
    }
}
