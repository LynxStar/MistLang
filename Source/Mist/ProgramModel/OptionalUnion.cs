using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel;

internal static class OptionalUnion
{
    public static bool IsVoid(IMistType type)
    {
        return OptionalDecisions.IsVoid(type);
    }

    public static bool ContainsVoid(IMistType type)
    {
        return OptionalDecisions.ContainsVoid(type, OptionalTypeFacts.Instance);
    }

    public static bool IsOptional(IMistType type)
    {
        return OptionalDecisions.IsOptional(type, OptionalTypeFacts.Instance);
    }

    public static bool AdmitsConditionalAccess(IMistType type)
    {
        return OptionalDecisions.AdmitsConditionalAccess(type, OptionalTypeFacts.Instance);
    }

    public static IMistType? InnerType(IMistType type)
    {
        return OptionalDecisions.InnerType(type, OptionalTypeFacts.Instance);
    }
}