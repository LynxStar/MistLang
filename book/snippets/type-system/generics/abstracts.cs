#nullable enable annotations
namespace Snippet;
internal class ContainerReader
{
    public static int Read(IGenericContainer_Of_Int32 items)
    {
        return items.GetItem();
    }
}

#nullable enable annotations
namespace Snippet;
internal interface IGenericContainer_Of_Int32
{
    public int GetItem();
}
