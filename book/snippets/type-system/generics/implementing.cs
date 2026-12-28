#nullable enable annotations
namespace Snippet;
internal class BoxExample
{
    public static IGenericContainer_Of_Int32 Create()
    {
        return ((IGenericContainer_Of_Int32)new GenericBox_Of_Int32(42));
    }
}

#nullable enable annotations
namespace Snippet;
public class GenericBox_Of_Int32 : IGenericContainer_Of_Int32
{
    private int item;
    public GenericBox_Of_Int32(int item)
    {
        this.item = item;
    }
    public int GetItem()
    {
        return this.item;
    }
}
