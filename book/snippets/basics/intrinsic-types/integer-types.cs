#nullable enable annotations
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int i = 42;
        uint ui = 100U;
        long l = 100L;
        ulong ul = 999UL;
        short s = unchecked((short)16);
        ushort us = unchecked((ushort)32);
        byte b = unchecked((byte)255);
        int t1 = unchecked(-(128));
        sbyte sb = ((sbyte)t1);
        return 0;
    }
}
