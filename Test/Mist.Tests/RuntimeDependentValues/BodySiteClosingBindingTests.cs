using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The node that writes a type in a body owns the capture of a value written in a dependent slot of it
/// (runtime-dependent-values Requirement 5; MIST-1373). A dependent parameter whose only source is a slot under
/// <c>unknown</c> nested in another type's argument is not inferable (Requirement 8.3).
/// </summary>
[Trait("Tier", "2")]
public sealed class BodySiteClosingBindingTests
{
    private readonly RuntimeSlotFragments fixture = new();
    private readonly ClassType ring;

    public BodySiteClosingBindingTests()
    {
        ring = fixture.Ring();
        _ = fixture.Binding.Local("n", fixture.Int);
    }

    [Fact]
    public void ATypedForeachVariableOwnsTheCaptureOfItsType()
    {
        var (array, _) = fixture.Array();
        var ringOfN = fixture.Close(ring, CaptureClosingOfN().Value);
        _ = fixture.Binding.Local("rings", fixture.Close(array, ringOfN, new UnknownValueType(fixture.Int)));
        var loop = Assert.IsType<ForEachStatement>(fixture.Binding.BindStatement("foreach(Ring<n> r in rings) { }"));

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(CaptureOfN(loop.Captures).Value, Slot(loop.Variable.Type));
    }

    [Fact]
    public void ATypedDeconstructionOwnsTheCapturesOfItsTargetsTypes()
    {
        var deconstruction = Assert.IsType<TupleDeconstructionStatement>(fixture.Binding.BindStatement("(Ring<n> x, int y) = (new Ring<n>(), 1);"));

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(CaptureOfN(deconstruction.Captures).Value, Slot(deconstruction.Targets[0].Type));
    }

    [Theory]
    [InlineData("with Ring<n> w = new Ring<n>();")]
    [InlineData("with Ring<n> _ = new Ring<n>();")]
    public void AWithBindingOwnsTheCaptureOfTheKeyItNames(string statement)
    {
        var ambient = Assert.IsType<WithBlockStatement>(Assert.Single(fixture.Binding.BindStatements(statement).Statements));

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(CaptureOfN(ambient.Captures).Value, Slot(ambient.KeyType));
    }

    [Fact]
    public void ADefaultOwnsTheCaptureOfItsType()
    {
        var defaulted = Assert.IsType<DefaultExpression>(fixture.Binding.BindPostfix("default(Ring<n>)"));

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(CaptureOfN(defaulted.Captures).Value, Slot(defaulted.Type));
    }

    [Fact]
    public void AnArrayCreationOwnsTheCaptureOfItsElementTypeAheadOfItsLength()
    {
        _ = fixture.Array();
        var cell = new StructType("Cell<>", "Probe", fixture.Binding.Types, null, null);
        _ = fixture.Slot(cell, "N");
        fixture.Binding.Register(cell);
        var fixedLength = Assert.IsType<ArrayCreationExpression>(fixture.Binding.BindPostfix("new Cell<n>[3]"));
        var sized = Assert.IsType<ArrayCreationExpression>(fixture.Binding.BindPostfix("new Cell<n>[n]"));

        Assert.Empty(fixture.Binding.Errors());
        Assert.Same(CaptureOfN(fixedLength.Captures).Value, Slot(fixedLength.ElementType));
        Assert.Equal(2, sized.Captures.Count);
        Assert.Same(sized.Captures[0].Value, Slot(sized.ElementType));
        Assert.Same(sized.Size, sized.Captures[1].Initializer);
    }

    [Fact]
    public void AMethodGroupNamedAsAValueOwnsTheCapturesOfItsStatedArguments()
    {
        var bag = Bag();
        var probe = fixture.Class("Probe");
        var first = RuntimeSlotFragments.Method(probe, "First", true, fixture.Int);
        var t = BindingFragments.Parameter(first, "T");
        first.ParametersList.Add(new Parameter("items", fixture.Close(bag, t)));
        var statements = fixture.BindInStaticMember(probe, """
            func<Bag<Ring<n>>, int> bare = First<Ring<n>>;
            func<Bag<Ring<n>>, int> qualified = Probe.First<Ring<n>>;
            """).Statements;

        Assert.Empty(fixture.Binding.Errors());
        Assert.All(statements, statement =>
        {
            var reference = Assert.IsType<FunctionReferenceExpression>(Initializer(statement));
            Assert.Same(CaptureOfN(reference.Captures).Value, Slot(reference.TypeArguments[0]));
        });
    }

    [Fact]
    public void AUnionTestAdmitsAClosingThatDiffersOnlyInARuntimeSlotAndRefusesAnotherLiteral()
    {
        var interner = fixture.Binding.Built.Interner;
        var text = fixture.Binding.Built.Type("String");
        _ = fixture.Binding.Local("a", interner.GetOrCreateUnionType([fixture.Close(ring, CaptureClosingOfN().Value), text]));
        _ = fixture.Binding.Local("b", interner.GetOrCreateUnionType([fixture.Close(ring, fixture.Literal(5)), text]));
        var admitted = fixture.Binding.BindStatement("var found = a is Ring<n> x;");
        var test = Assert.IsType<IsPatternExpression>(Initializer(admitted));

        Assert.Empty(fixture.Binding.Errors());
        Assert.NotNull(Assert.IsType<TypeTestPattern>(test.Pattern).Constituent);

        _ = fixture.Binding.BindStatement("var lost = b is Ring<7> y;");
        Assert.Equal(["MIST0345"], fixture.Binding.Errors().Select(error => error.Number.Value));
    }

    [Theory]
    [InlineData("int Local(Ring<n> r) { return 1; }")]
    [InlineData("Ring<n> Made() { return new Ring<n>(); }")]
    [InlineData("func<Ring<5>, int> f = (Ring<n> r) => 1;")]
    [InlineData("var t = Ring<n>;")]
    public void ASignatureWrittenInABodyAndATypeValueStillRefuseAValuesName(string statement)
    {
        _ = fixture.Binding.BindStatements(statement);

        Assert.Contains("MIST0487", fixture.Binding.Errors().Select(error => error.Number.Value));
    }

    [Fact]
    public void ASlotUnderUnknownNestedInAnArgumentIsNotInferableWhereADirectOneIs()
    {
        var bag = Bag();
        var probe = fixture.Class("Probe");
        var one = RuntimeSlotFragments.Method(probe, "One", true, fixture.Int);
        one.ParametersList.Add(new Parameter("ring", fixture.Close(ring, fixture.MethodSlot(one))));
        var len = RuntimeSlotFragments.Method(probe, "Len", true, fixture.Int);
        len.ParametersList.Add(new Parameter("rings", fixture.Close(bag, fixture.Close(ring, fixture.MethodSlot(len)))));
        var made = RuntimeSlotFragments.Method(probe, "Made", true, fixture.Int);
        made.ParametersList.Add(new Parameter("make",
            fixture.Binding.Built.Interner.GetOrCreateFunctionType([], fixture.Close(ring, fixture.MethodSlot(made)))));
        var unknown = fixture.Close(ring, UnknownType.Instance);
        _ = fixture.Binding.Local("r", unknown);
        _ = fixture.Binding.Local("written", fixture.Close(bag, unknown));
        var direct = Assert.IsType<InvocationExpression>(Initializer(
            Assert.Single(fixture.BindInStaticMember(probe, "var one = One(r);").Statements)));

        Assert.Empty(fixture.Binding.Errors());
        _ = Assert.Single(direct.Captures);

        _ = fixture.BindInStaticMember(probe, """
            var listed = Len(written);
            var make = () => new Bag<Ring<n>>();
            var made = Len(make());
            var each = Made(() => new Ring<n>());
            """);
        Assert.Equal(
            ["MIST0490 Bag<Ring<unknown>>", "MIST0490 Bag<Ring<unknown>>", "MIST0490 func<Ring<unknown>>"],
            fixture.Binding.Errors().Select(error => $"{error.Number.Value} {error.Message.Split('\'')[3]}"));
    }

    private ClassType Bag()
    {
        var bag = fixture.Class("Bag<>");
        _ = DeclarationFragments.Parameter(bag, bag.Scope, "T");
        return bag;
    }

    private SlotCapture CaptureClosingOfN()
    {
        var n = fixture.Binding.Scope.Locals["n"];
        return new SlotCapture(n.Name, fixture.Int, fixture.Int, HandBuiltRefinements.Read(n), 0);
    }

    private static Expression? Initializer(Statement statement)
    {
        return Assert.IsType<LocalDeclarationStatement>(statement).Initializer is ImplicitConversionExpression conversion
            ? conversion.Operand
            : Assert.IsType<LocalDeclarationStatement>(statement).Initializer;
    }

    private static SlotCapture CaptureOfN(IReadOnlyList<SlotCapture> captures)
    {
        var capture = Assert.Single(captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        return capture;
    }

    private static IMistType Slot(IMistType type)
    {
        return Assert.Single(Assert.IsType<ConstructedType>(type).TypeArguments);
    }
}