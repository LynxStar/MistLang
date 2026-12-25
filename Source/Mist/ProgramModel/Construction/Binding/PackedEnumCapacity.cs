namespace Mist.ProgramModel.Construction.Binding;

internal static class PackedEnumCapacity
{
    public const int Bits = 65535 * 8;

    public const string Reason = "The C#/.NET backend's packed enum tables require array elements of at most 65535 bytes";
}