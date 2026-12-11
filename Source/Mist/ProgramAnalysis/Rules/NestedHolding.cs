using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// What each side of a slot nested in a type argument or an array's element holds where a call's own value
/// meets a name written for its refinement (runtime-dependent-values Requirements 1.1, 1.7, 2.3 and 2.5). Both
/// sides spell the slot with the same name, as <c>Cell&lt;x&gt;[]</c> and <c>Cell&lt;x&gt;[]</c>, so the message
/// says how they differ, why a nested slot must match exactly, and what the program can write instead.
/// <see cref="Returned"/> is the side the call's value is on: its result, or the argument its parameter takes.
/// </summary>
internal sealed record NestedHolding(SlotCapture Own, bool Returned, string Element, string Refinement, string? Container)
{
    public static OptionalValue Absent { get; } = new(SlotKind.Name, null);

    public OptionalValue Explain(InvocationExpression call, string written)
    {
        return new OptionalValue(SlotKind.Name, new NameValue(Explain(Returned, Spell(call), Element, Own.Name, written, Refinement, Container)));
    }

    public static string Explain(bool returned, string call, string element, string value, string written, string refinement, string? container)
    {
        var (nested, shared, passed) = container is null
            ? ("an array's element", "the array", "an array")
            : ("a type argument", $"the '{container}'", $"a '{container}'");
        var holds = returned ? $"the result of '{call}' holds" : $"'{call}' takes";
        var remedy = returned
            ? "Declare the local with 'var' to keep the call's own type"
            : $"Pass {passed} that a call closed with '{value}' produced, directly or through a local declared with 'var'";

        return $": {holds} '{element}'s of exactly the value '{value}' had at the call, while '{written}' as written holds '{element}'s of any value in '{refinement}', "
            + $"and a slot nested in {nested} must match exactly because {shared} is shared. {remedy}";
    }

    public static string Spell(InvocationExpression call)
    {
        var name = call.Receiver is MethodReferenceExpression callee ? callee.Method.Name : RefinementFindings.Display(call.Receiver);
        var stated = ClosingSites.Stated(call) is { Count: > 0 } arguments ? $"<{string.Join(", ", arguments.Select(Written))}>" : "";

        return $"{name}{stated}({string.Join(", ", call.Arguments.Select(RefinementFindings.Display))})";
    }

    private static string Written(IMistType argument)
    {
        return argument switch
        {
            CapturedValue captured => captured.WrittenName,
            LiftedType lifted => lifted.Name,
            _ => TypeDisplay.Mist(argument),
        };
    }
}