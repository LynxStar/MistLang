using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model;

/// <summary>
/// Names the static class an extension block emits as: <c>{Receiver}Extensions_{file}_{index}</c>.
/// <para>
/// Sanitising is not cosmetic. An array or generic receiver's model name carries angle brackets and
/// commas, which C# re-parses as a generic class declaration colliding with the user's own type, so
/// the name is reduced to identifier characters rather than trusted to be one.
/// </para>
/// </summary>
internal static class CarrierNames
{
    public static string For(IMistType receiver, string? sourcePath, int indexInUnit)
    {
        return CarrierName.For(receiver, sourcePath, indexInUnit, PlatformPaths.Instance);
    }
}