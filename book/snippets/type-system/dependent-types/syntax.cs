#nullable enable annotations
namespace Snippet;
internal class BufferExample
{
    public static int Size()
    {
        return new FixedBuffer_Of_Runtime_Int32(5).GetSize();
    }
}

#nullable enable annotations
namespace Snippet;
public class FixedBuffer_Of_Runtime_Int32
{
    internal int __value_Snippet_FixedBuffer___Size;
    public int GetSize()
    {
        return this.__value_Snippet_FixedBuffer___Size;
    }
    public FixedBuffer_Of_Runtime_Int32(int Size)
    {
        this.__value_Snippet_FixedBuffer___Size = Size;
    }
}
