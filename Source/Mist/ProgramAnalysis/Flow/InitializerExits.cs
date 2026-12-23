using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// C# cannot return from inside an object initializer, so the emitter evaluates every operand up to the last
/// entry that propagates before it writes the construction. A value such an entry follows is still its
/// statement's when the entry leaves, whether or not a later operand can throw.
/// </summary>
internal static class InitializerExits
{
    public static bool FollowArguments(NewExpression creation)
    {
        return creation.Initializer.Any(StatementExits.Propagates);
    }

    public static bool Follow(NewExpression creation, ObjectInitializerAssignment entry)
    {
        return creation.Initializer.SkipWhile(other => !ReferenceEquals(other, entry)).Skip(1).Any(StatementExits.Propagates);
    }
}