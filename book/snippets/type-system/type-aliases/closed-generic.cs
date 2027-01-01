#nullable enable annotations
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        GenericBox_Of_Int32 intBox = new GenericBox_Of_Int32(42);
        GenericBox_Of_String strBox = new GenericBox_Of_String("Mist");
    }
}

#nullable enable annotations
namespace Snippet;
public class GenericBox_Of_Int32
{
    public int value;
    public GenericBox_Of_Int32(int v)
    {
        this.value = v;
    }
}

#nullable enable annotations
namespace Snippet;
public class GenericBox_Of_String
{
    public string value;
    public GenericBox_Of_String(string v)
    {
        this.value = v;
    }
}
