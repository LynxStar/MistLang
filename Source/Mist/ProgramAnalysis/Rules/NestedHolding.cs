using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal enum HeldAt
{
    Elsewhere,
    Initializer,
    Assignment,
    Return,
    Argument,
}

/// <summary>
/// What each side of a slot nested in a type argument or an array's element holds where a call's own value
/// meets a name written for its refinement (runtime-dependent-values Requirements 1.1, 1.7, 2.3 and 2.5). Both
/// sides spell the slot with the same name, as <c>Cell&lt;x&gt;[]</c> and <c>Cell&lt;x&gt;[]</c>, so the message
/// says how they differ, why a nested slot must match exactly, and what the program can write instead.
/// <see cref="Returned"/> is the side the call's value is on: its result, or the argument its parameter takes.
/// The call's result is offered the fix its site (<see cref="HeldAt"/>) allows: <c>var</c> only for a local it
/// initializes, a new local for an assignment, and a dependent parameter for a method's return or for a parameter of
/// one of the program's own methods; elsewhere no fix is offered.
/// </summary>
internal sealed record NestedHolding(SlotCapture Own, bool Returned, string Element, string Refinement, string? Container)
{
    public static OptionalValue Absent { get; } = new(SlotKind.Name, null);

    public OptionalValue Explain(InvocationExpression call, string written, HeldAt at, InvocationExpression? taker)
    {
        var remedy = Remedy(Returned, at, Name(call), taker is null ? null : Name(taker), Own.Name, Container);

        return new OptionalValue(SlotKind.Name, new NameValue(Explain(Returned, Spell(call), Element, Own.Name, written, Refinement, Container, remedy)));
    }

    public static string Explain(bool returned, string call, string element, string value, string written, string refinement, string? container, string? remedy)
    {
        var (nested, shared) = container is null ? ("an array's element", "the array") : ("a type argument", $"the '{container}'");
        var holds = returned ? $"the result of '{call}' holds" : $"'{call}' takes";

        return $": {holds} '{element}'s of exactly the value '{value}' had at the call, while '{written}' as written holds '{element}'s of any value in '{refinement}', "
            + $"and a slot nested in {nested} must match exactly because {shared} is shared" + (remedy is null ? "" : $". {remedy}");
    }

    public static string? Remedy(bool returned, HeldAt at, string callee, string? taker, string value, string? container)
    {
        if(!returned)
        {
            return $"Pass {(container is null ? "an array" : $"a '{container}'")} that a call closed with '{value}' produced, directly or through a local declared with 'var'";
        }

        return at switch
        {
            HeldAt.Initializer => "Declare the local with 'var' to keep the call's own type",
            HeldAt.Assignment => "Keep the result in a new local declared with 'var' to keep the call's own type",
            HeldAt.Return => $"Give the method a dependent parameter, as '{callee}' has, write the return type with it, and close the call with it",
            HeldAt.Argument when taker is not null =>
                $"Give '{taker}' a dependent parameter, as '{callee}' has, write the parameter's type with it, and close the call to '{taker}' with '{value}'",
            _ => null,
        };
    }

    public static (HeldAt At, InvocationExpression? Taker) Site(AnalysisContext context, Expression value)
    {
        if(context.RootOf(value) is not { } root)
        {
            return (HeldAt.Elsewhere, null);
        }

        var walked = BodyWalker.DescendantsAndSelf(root, false, static (node, inside) => inside || node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression);

        foreach(var (node, nested) in walked)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Local.IsRef: false } declaration when ReferenceEquals(declaration.Initializer, value):
                    return (HeldAt.Initializer, null);

                case AssignmentExpression assignment when ReferenceEquals(assignment.Value, value):
                    return (HeldAt.Assignment, null);

                case ReturnStatement returned when ReferenceEquals(returned.Value, value):
                    return (!nested && !returned.IsRef && context.MemberOf(value) is Method ? HeldAt.Return : HeldAt.Elsewhere, null);

                case InvocationExpression call when call.Arguments.Any(argument => ReferenceEquals(argument, value)):
                    return (call.Method?.SourceDeclaration ?? call.Method) is { DeclarationNode: { } declared, DeclaringType.Assembly.Kind: MistAssemblyKind.Self }
                        && context.IsInSource(declared)
                        ? (HeldAt.Argument, call)
                        : (HeldAt.Elsewhere, null);
            }
        }

        return (HeldAt.Elsewhere, null);
    }

    public static string Spell(InvocationExpression call)
    {
        var stated = ClosingSites.Stated(call) is { Count: > 0 } arguments ? $"<{string.Join(", ", arguments.Select(Written))}>" : "";

        return $"{Callee(call)}{stated}({string.Join(", ", call.Arguments.Select(RefinementFindings.Display))})";
    }

    private static string Callee(InvocationExpression call)
    {
        return call.Receiver is MethodReferenceExpression callee ? callee.Method.Name : RefinementFindings.Display(call.Receiver);
    }

    private static string Name(InvocationExpression call)
    {
        return call.Method?.Name ?? Callee(call);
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