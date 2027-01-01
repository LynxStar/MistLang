#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        GenericBox_Of_Int32 box = new GenericBox_Of_Int32(42);
        Console.WriteLine(MistText.Format(((object)box.GetItem())));
        string result = Utilities.Identity("hello");
        Console.WriteLine(result);
        IGenericContainer_Of_Int32 container = ((IGenericContainer_Of_Int32)new GenericBox_Of_Int32(99));
        Console.WriteLine(MistText.Format(((object)container.GetItem())));
    }
}
