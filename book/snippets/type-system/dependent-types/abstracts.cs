#nullable enable annotations
namespace Snippet;
public class TinyCollection : IFixedCollection_Of_Int32_8
{
    public int GetSize()
    {
        return 8;
    }
    public string GetInfo()
    {
        return (("TinyCollection(size=" + MistText.Format(this.GetSize())) + ")");
    }
}

#nullable enable annotations
namespace Snippet;
public interface IFixedCollection_Of_Int32_8
{
    public int GetSize();
    public string GetInfo();
}
