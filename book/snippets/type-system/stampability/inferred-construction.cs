#nullable enable annotations
using Console = System.Console;
namespace StampableInference;
public class Program
{
    public static void Main(string[] args)
    {
        Box_Of_Int32[] numbers = new Box_Of_Int32[2];
        Console.WriteLine(("numbers[0].Item=" + MistText.Format(numbers[0].Item)));
        Box_Of_String text = new Box_Of_String("ready");
        Console.WriteLine(("text.Item=" + text.Item));
    }
}

#nullable enable annotations
namespace StampableInference;
public struct Box_Of_Int32
{
    public int Item;
}

#nullable enable annotations
namespace StampableInference;
public struct Box_Of_String
{
    public string Item;
    public Box_Of_String(string item)
    {
        this.Item = item;
    }
}
