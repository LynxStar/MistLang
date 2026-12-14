using global::Standard;

namespace Snippet;

public class DependentMethods
{
    public static void Repeat<TN>(string text)
        where TN : IConstIntegral
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"  Repeat<{((int)TN.Value)}>: {text}"));
    }

    public static string Process<TN>(global::Snippet.FixedBuffer<TN> buf)
        where TN : IConstIntegral
    {
        return global::System.FormattableString.Invariant($"Processed buffer of size {buf.GetSize()}");
    }

    public DependentMethods()
    {
    }

    public static DependentMethods __CreateDefault()
    {
        return new DependentMethods();
    }
}
