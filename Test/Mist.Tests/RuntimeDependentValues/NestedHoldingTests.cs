using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The MIST0626 message where a call's own value meets a slot written with a name for its refinement, nested in
/// an array's element or a type argument (runtime-dependent-values Requirements 1.1, 1.7, 2.3 and 2.5): both sides
/// spell the slot alike, so the message says what each side holds, that a nested slot must match exactly because
/// its container is shared, and what the program can write instead, for the call's result and for its argument. The
/// result's fix follows its site: an initializer, an assignment, a method's return or a source method's argument.
/// </summary>
[Trait("Tier", "1")]
public sealed class NestedHoldingTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly LocalVariable x;
    private readonly LocalVariable a;

    public NestedHoldingTests()
    {
        x = new LocalVariable("x", slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));
        a = new LocalVariable("a", slots.Int);
    }

    private (SlotCapture Own, InvocationExpression Call) Call(string name, params Expression[] arguments)
    {
        var own = slots.Capture(x, slots.Int);
        var method = new Method(name, slots.Int, [], new MemberModifiers { IsStatic = true });
        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), method, [own.Value]);

        return (own, new InvocationExpression(HandBuiltModel.Node(), callee, arguments, slots.Int, method, []) { Captures = [own] });
    }

    private static string Rendered(string source, string target, OptionalValue holding, string left = "x", string right = "x")
    {
        ImmutableArray<SlotValue> arguments =
        [
            new TypeValue(source, source), new TypeValue(target, target), new NameValue(left), new NameValue(right), new OptionalValue(SlotKind.Name, null), holding,
        ];

        return DiagnosticRenderer.Render(ProgramAnalysisDiagnostics.ClosingNotProven, arguments);
    }

    [Fact]
    public void ACallsResultSaysItHoldsTheValueAtTheCallAndTheWrittenTypeHoldsAnyValueInItsRefinement()
    {
        var (own, call) = Call("Many");
        var holding = new NestedHolding(own, Returned: true, "Cell", "Range", Container: null);

        Assert.Equal(
            "'Cell<x>[]' is not proven to be 'Cell<x>[]': 'x' and 'x' are not proven identical: the result of 'Many<x>()' holds 'Cell's of exactly the value 'x' had "
            + "at the call, while 'Cell<x>[]' as written holds 'Cell's of any value in 'Range', and a slot nested in an array's element must match exactly because "
            + "the array is shared. Declare the local with 'var' to keep the call's own type.",
            Rendered("Cell<x>[]", "Cell<x>[]", holding.Explain(call, "Cell<x>[]", HeldAt.Initializer, taker: null)));
    }

    [Fact]
    public void AnArgumentSaysTheCallTakesTheValueAtTheCallAndTheWrittenTypeHoldsAnyValueInItsRefinement()
    {
        var (own, call) = Call("FirstOf", HandBuiltRefinements.Read(a));
        var holding = new NestedHolding(own, Returned: false, "Cell", "Range", Container: null);

        Assert.Equal(
            "'Cell<Range>[]' is not proven to be 'Cell<x>[]': 'Range' and 'x' are not proven identical: 'FirstOf<x>(a)' takes 'Cell's of exactly the value 'x' had "
            + "at the call, while 'Cell<Range>[]' as written holds 'Cell's of any value in 'Range', and a slot nested in an array's element must match exactly "
            + "because the array is shared. Pass an array that a call closed with 'x' produced, directly or through a local declared with 'var'.",
            Rendered("Cell<Range>[]", "Cell<x>[]", holding.Explain(call, "Cell<Range>[]", HeldAt.Elsewhere, taker: null), left: "Range"));
    }

    [Fact]
    public void AContainerOtherThanAnArrayIsNamedAsTheTypeArgumentsHolder()
    {
        Assert.Equal(
            ": 'Fill<x>(a)' takes 'Ring's of exactly the value 'x' had at the call, while 'List<Ring<x>>' as written holds 'Ring's of any value in 'Range', and a "
            + "slot nested in a type argument must match exactly because the 'List' is shared. Pass a 'List' that a call closed with 'x' produced, directly or "
            + "through a local declared with 'var'",
            NestedHolding.Explain(
                returned: false, "Fill<x>(a)", "Ring", "x", "List<Ring<x>>", "Range", "List", NestedHolding.Remedy(returned: false, HeldAt.Elsewhere, "Fill", taker: null, "x", "List")));
    }

    [Fact]
    public void ACallsResultIsOfferedOnlyTheFixItsSiteAllows()
    {
        const string held = "the result of 'Many<x>()' holds 'Cell's of exactly the value 'x' had at the call, while 'Cell<Range>[]' as written holds 'Cell's of any value "
            + "in 'Range', and a slot nested in an array's element must match exactly because the array is shared";

        static string explained(HeldAt at, string? taker = null)
        {
            return NestedHolding.Explain(
                returned: true, "Many<x>()", "Cell", "x", "Cell<Range>[]", "Range", container: null, NestedHolding.Remedy(returned: true, at, "Many", taker, "x", container: null));
        }

        Assert.Equal($": {held}. Declare the local with 'var' to keep the call's own type", explained(HeldAt.Initializer));
        Assert.Equal($": {held}. Keep the result in a new local declared with 'var' to keep the call's own type", explained(HeldAt.Assignment));
        Assert.Equal(
            $": {held}. Give the method a dependent parameter, as 'Many' has, write the return type with it, and close the call with it", explained(HeldAt.Return));
        Assert.Equal(
            $": {held}. Give 'Take' a dependent parameter, as 'Many' has, write the parameter's type with it, and close the call to 'Take' with 'x'",
            explained(HeldAt.Argument, "Take"));
        Assert.Equal($": {held}", explained(HeldAt.Argument));
        Assert.Equal($": {held}", explained(HeldAt.Elsewhere));
    }

    [Fact]
    public void WithoutAHoldingTheMessageIsTheIdentityAlone()
    {
        Assert.Equal(
            "'Cell<15>[]' is not proven to be 'Cell<Range>[]': '15' and 'Range' are not proven identical.",
            Rendered("Cell<15>[]", "Cell<Range>[]", NestedHolding.Absent, left: "15", right: "Range"));
    }
}