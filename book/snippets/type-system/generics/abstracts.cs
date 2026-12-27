using Standard;

namespace Snippet;

internal interface IGenericContainer<T>
{
    T GetItem();
}

internal class ContainerReader
{
    public static int Read(IGenericContainer<int> items)
    {
        return items.GetItem();
    }

    public ContainerReader()
    {
    }

    public static ContainerReader __CreateDefault()
    {
        return new ContainerReader();
    }
}
