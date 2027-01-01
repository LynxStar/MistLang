using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class NestedClosingBindingTests
{
    private readonly RuntimeSlotFragments fixture = new();
    private readonly ClassType ring;
    private readonly ClassType bag;
    private readonly ClassType counter;

    public NestedClosingBindingTests()
    {
        ring = fixture.Ring();
        bag = fixture.Class("Bag<>");
        _ = DeclarationFragments.Parameter(bag, bag.Scope, "T");
        counter = fixture.Class("Counter<>");
        _ = DeclarationFragments.Parameter(counter, counter.Scope, "T");
        _ = fixture.Binding.Local("n", fixture.Int);
    }

    [Fact]
    public void AStatedMethodArgumentCapturesTheValueOfAClosingNestedInIt()
    {
        var probe = fixture.Class("Probe");
        var first = RuntimeSlotFragments.Method(probe, "First", true, fixture.Int);
        first.ParametersList.Add(new Parameter("items", fixture.Close(bag, BindingFragments.Parameter(first, "T"))));
        var inst = RuntimeSlotFragments.Method(probe, "Inst", false, fixture.Int);
        inst.ParametersList.Add(new Parameter("items", fixture.Close(bag, BindingFragments.Parameter(inst, "T"))));
        var get = RuntimeSlotFragments.Method(counter, "Get", true, fixture.Int);
        _ = BindingFragments.Parameter(get, "U");
        var n = fixture.Binding.Scope.Locals["n"];
        var captured = new SlotCapture(n.Name, fixture.Int, fixture.Int, HandBuiltRefinements.Read(n), 0);
        _ = fixture.Binding.Local("bag", fixture.Close(bag, fixture.Close(ring, captured.Value)));
        _ = fixture.Binding.Local("probe", probe);
        var calls = fixture.BindInStaticMember(probe, """
            var a = First<Ring<n>>(bag);
            var b = Probe.First<Ring<n>>(bag);
            var c = probe.Inst<Ring<n>>(bag);
            var d = Counter<int>.Get<Ring<n>>();
            """).Statements.Cast<LocalDeclarationStatement>().Select(declaration => Assert.IsType<InvocationExpression>(declaration.Initializer)).ToList();

        Assert.Empty(fixture.Binding.Errors());
        Assert.Equal(4, calls.Count);
        Assert.All(calls, call => Assert.Same(CaptureOfN(call.Captures).Value, Slot(Stated(call)[0])));
    }

    [Fact]
    public void ACallThroughAClosedTypeOwnsTheCapturesOfThatClosing()
    {
        var holder = fixture.Class("Holder<>");
        _ = fixture.Slot(holder, "N");
        _ = RuntimeSlotFragments.Method(counter, "Read", true, fixture.Int);
        _ = RuntimeSlotFragments.Method(holder, "Read", true, fixture.Int);
        var nested = Assert.IsType<InvocationExpression>(fixture.Binding.BindPostfix("Counter<Ring<n>>.Read()"));
        var direct = Assert.IsType<InvocationExpression>(fixture.Binding.BindPostfix("Holder<n>.Read()"));

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(CaptureOfN(nested.Captures).Value, Nested(Through(nested)));
        Assert.Same(CaptureOfN(direct.Captures).Value, Slot(Through(direct)));
    }

    [Fact]
    public void AnUninitializedLocalAndAForInitializerOwnTheCapturesOfTheirWrittenTypes()
    {
        var statements = fixture.Binding.BindStatements("""
            Bag<Ring<n>> held;
            for(Ring<n> r = new Ring<n>(); false; )
            {
            }
            """).Statements;
        var held = Assert.IsType<LocalDeclarationStatement>(statements[0]);
        var initializer = Assert.IsType<LocalDeclarationStatement>(Assert.IsType<ForStatement>(statements[1]).Initializer);

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(CaptureOfN(held.Captures).Value, Nested(held.Local.Type));
        Assert.Same(CaptureOfN(initializer.Captures).Value, Slot(initializer.Local.Type));
        Assert.NotSame(initializer.Captures[0], Assert.Single(Assert.IsType<NewExpression>(initializer.Initializer).Captures));
    }

    [Fact]
    public void ABareTypePatternOwnsTheCapturesOfItsTestedType()
    {
        _ = fixture.Binding.Local("u", UnknownType.Instance);
        var statements = fixture.Binding.BindStatements("""
            var a = u is Ring<n>;
            var b = u switch { Ring<n> => 1, _ => 0 };
            """).Statements;
        var bare = Assert.IsType<TypeTestPattern>(Assert.IsType<IsPatternExpression>(Assert.IsType<LocalDeclarationStatement>(statements[0]).Initializer).Pattern);
        var arm = Assert.IsType<TypeTestPattern>(Assert.IsType<SwitchExpression>(Assert.IsType<LocalDeclarationStatement>(statements[1]).Initializer).Arms[0].Pattern);

        Assert.Empty(fixture.Binding.Errors());
        Assert.All(new[] { bare, arm }, test => Assert.Same(CaptureOfN(test.Captures).Value, Slot(test.NarrowedType)));
    }

    [Fact]
    public void AValuesNameInTheSamePositionsOfASignatureIsStillRefused()
    {
        var probe = fixture.Class("Probe");
        fixture.ResolveMethod(probe, "public static void Listed(int n, Bag<Ring<n>> items) { }");
        fixture.ResolveMethod(probe, "public static void Counted(int n, Counter<Ring<n>> counter) { }");

        Assert.Equal(
            ["MIST0487 n", "MIST0487 n"],
            fixture.Binding.Errors().Select(error => $"{error.Number.Value} {error.Message.Split('\'')[1]}"));
    }

    private static SlotCapture CaptureOfN(IReadOnlyList<SlotCapture> captures)
    {
        var capture = Assert.Single(captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        return capture;
    }

    private static IMistType Slot(IMistType type)
    {
        return Assert.IsType<ConstructedType>(type).TypeArguments[0];
    }

    private static IMistType Nested(IMistType type)
    {
        return Slot(Slot(type));
    }

    private static IReadOnlyList<IMistType> Stated(InvocationExpression call)
    {
        return call.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => throw new InvalidOperationException($"No stated arguments on a {call.Receiver.GetType().Name}."),
        };
    }

    private static IMistType Through(InvocationExpression call)
    {
        return Assert.IsType<TypeReferenceExpression>(Assert.IsType<MemberAccessExpression>(call.Receiver).Receiver).ReferencedType;
    }
}