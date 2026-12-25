namespace Mist.ProgramModel.Model.Types;

internal sealed record FlagLimit(int Bits, string Reason)
{
    public static readonly FlagLimit Compiler = new(int.MaxValue, $"The compiler counts at most {int.MaxValue} flags in a packed enum");
}