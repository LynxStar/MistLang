#nullable enable annotations
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        GenericBox_Of_Int32 boxInt = new GenericBox_Of_Int32(7);
        GenericBox_Of_String boxStr = new GenericBox_Of_String("world");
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
