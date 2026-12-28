#nullable enable annotations
namespace Snippet;
public class TypeIdentity
{
    public static string AcceptFive(FixedBuffer_Of_Runtime_Int32 buf)
    {
        return (("Accepted FixedBuffer<" + MistText.Format(buf.GetSize())) + ">");
    }
}
