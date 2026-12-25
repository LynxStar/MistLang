using Standard;

namespace OperatorExample;

public enum Mode : int
{
    Execute = 8,
}

public class Program
{
    private static int Low(int value)
    {
        return unchecked((int)(((int)(value)) & ((int)(7))));
    }

    private static int Pick(int bits, int n)
    {
        return unchecked((int)(((int)(bits)) >> ((int)(unchecked((int)(((int)(n)) & ((int)(31))))))));
    }

    public static void Main()
    {
        int flags = 5;
        int mask = 2;
        byte b = 15;
        byte low = unchecked((byte)(((byte)(b)) & ((byte)(15))));
        b &= unchecked((byte)(~(4)));
        b |= 128;
        b ^= 1;
        b <<= ((int)(1));
        b >>= ((int)(2));
        System.Console.WriteLine(System.FormattableString.Invariant($"mask={low}, changed={b}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"and={unchecked((int)(((int)(flags)) & ((int)(1))))}, or={unchecked((int)(((int)(flags)) | ((int)(2))))}, xor={unchecked((int)(((int)(unchecked((int)(((int)(flags)) | ((int)(mask)))))) ^ ((int)(3))))}, not={unchecked((int)(~(flags)))}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"shift={unchecked((int)(((int)(1)) << ((int)(3))))}, bounded={Low(flags)}, picked={Pick(128, 35)}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"comparison={(unchecked((int)(((int)(flags)) & ((int)(1))))) == 1}, enum={((int)Mode.Execute)}"));
        System.Console.WriteLine(flags is 5 and not 6);
        System.Console.WriteLine(flags switch { 5 => "five", var _ => "other" });
        bool truth = true;
        System.Console.WriteLine(truth switch { true when new bool?(true).GetValueOrDefault() => "yes", false when new bool?(true).GetValueOrDefault() => "no", var _ => "future" });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
