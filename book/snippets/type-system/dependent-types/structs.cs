using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct FixedSpan<TLength>
    where TLength : IConstIntegral
{
    public static int Length => ((int)TLength.Value);

    private FixedSpan(global::Mist.Emission.CSharp.__StructInit marker)
    {
    }

    internal static FixedSpan<TLength> __FromParts(global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new FixedSpan<TLength>(default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly int GetLength()
    {
        return ((int)TLength.Value);
    }

    public readonly string Describe()
    {
        return global::System.FormattableString.Invariant($"FixedSpan<{((int)TLength.Value)}>");
    }

    public FixedSpan()
    {
    }

    public static FixedSpan<TLength> __CreateDefault()
    {
        return new FixedSpan<TLength>();
    }
}
