using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FrameEscapeSiteTests
{
    private readonly FrameFragments f = new();

    [Theory]
    [InlineData("holder-local")]
    [InlineData("holder-built-at-the-return")]
    [InlineData("holder-reassigned-from-a-heap-span-is-still-stack-bound")]
    public void AHolderOfStackMemoryIsRefusedAtTheReturn(string shape)
    {
        var st = Local("st", f.Span);
        var h = Local("h", f.Holder);
        var body = shape switch
        {
            "holder-local" => HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(h, f.NewHolder(Ref(st))), Return(Ref(h, 37))),
            "holder-built-at-the-return" => HandBuiltModel.Block(Declare(st, f.Stackalloc()), Return(f.NewHolder(Ref(st), 37))),
            _ => HandBuiltModel.Block(
                Declare(st, f.Stackalloc()), Declare(h, f.NewHolder(Ref(st))),
                Run(Assign(Ref(h), f.NewHolder(Ref(Parameter("p", f.Span))))), Return(Ref(h, 37))),
        };

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0265", "This 'Holder' refers to stackalloc memory");
    }

    [Fact]
    public void AStackSpanBoundByAPatternIsRefusedWhereTheBindingIsReturned()
    {
        var st = Local("st", f.Span);
        var three = Local("three", f.Span);
        var test = new IsPatternExpression(
            HandBuiltModel.Node(), Ref(st), new ProgramModel.Model.Patterns.TypeTestPattern(HandBuiltModel.Node(), f.Span, three), f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), new IfStatement(test, HandBuiltModel.Block(Return(Ref(three, 37))), null));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0265", "This 'Span");
    }

    // A switch arm's binding aliases the scrutinee as an `is` binding does (stack-only-types Requirement 8.1-8.2),
    // so returning the arm's binding returns the stack memory the scrutinee was declared from.
    [Fact]
    public void AStackSpanBoundByASwitchArmIsRefusedWhereTheArmReturnsIt()
    {
        var st = Local("st", f.Span);
        var three = Local("three", f.Span);
        var arm = new SwitchArm(
            HandBuiltModel.Node(), new ProgramModel.Model.Patterns.TypeTestPattern(HandBuiltModel.Node(), f.Span, three), null, Ref(three));
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Return(new SwitchExpression(HandBuiltModel.Node(37), Ref(st), [arm], f.Span)));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0265", "This 'Span");
    }

    // A ref-struct foreach variable is drawn from its collection, as a match enumerated from a span
    // is (stack-only-types Requirement 8.2/8.4), so it carries the frame the collection was built from.
    [Fact]
    public void ARefStructForEachVariableDrawnFromStackMemoryIsRefusedWhereTheLoopReturnsIt()
    {
        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), LoopReturningItsVariable(stackBacked: true)), "MIST0265", "This 'Holder' refers to stackalloc memory");
    }

    // The same loop over a caller's span returns nothing tied to this frame (stack-only-types Requirement 8.6).
    [Fact]
    public void ARefStructForEachVariableDrawnFromACallersSpanIsAdmittedWhereTheLoopReturnsIt()
    {
        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), LoopReturningItsVariable(stackBacked: false)));
    }

    [Fact]
    public void ALambdaResultOverItsOwnStackMemoryIsRefused()
    {
        var lambda = new LambdaExpression(
            HandBuiltModel.Node(), [], f.Stackalloc(37), null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Span));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), Run(lambda)), "MIST0265", "This 'Span");
    }

    [Theory]
    [InlineData("heap-declared-local", "local 'heap'")]
    [InlineData("parameter", "parameter 'p'")]
    [InlineData("field-of-this", "field 'Data' of 'this'")]
    [InlineData("field-of-a-heap-holder", "field 'Data' of local 'h'")]
    public void StackMemoryStoredWhereItOutlivesTheFrameIsRefusedAtTheValue(string shape, string destination)
    {
        var st = Local("st", f.Span);
        var heap = Local("heap", f.Span);
        var h = Local("h", f.Holder);
        Expression target = shape switch
        {
            "heap-declared-local" => Ref(heap),
            "parameter" => Ref(Parameter("p", f.Span)),
            "field-of-this" => new FieldReferenceExpression(HandBuiltModel.Node(), f.Data),
            _ => Member(Ref(h), f.Data),
        };
        var body = HandBuiltModel.Block(
            Declare(st, f.Stackalloc()),
            Declare(heap, Ref(Parameter("q", f.Span))),
            Declare(h, f.NewHolder(Ref(Parameter("r", f.Span)))),
            Run(Assign(target, Ref(st, 37))));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0266", $"cannot be stored in {destination}:");
    }

    [Fact]
    public void StackMemoryLentBesideAHeapHolderTheCallCouldStoreItInIsRefusedAtTheArgument()
    {
        var st = Local("st", f.Span);
        var h = Local("h", f.Holder);
        var body = HandBuiltModel.Block(
            Declare(st, f.Stackalloc()),
            Declare(h, f.NewHolder(Ref(Parameter("p", f.Span)))),
            Run(Call(f.Put, Ref(h), 0, Ref(st, 37))));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0267", "passed to 'Put' alongside local 'h'");
    }

    [Theory]
    [InlineData("local", "local 'x'")]
    [InlineData("alias-of-a-local", "local 'x'")]
    [InlineData("readonly-alias-of-a-local", "local 'x'")]
    [InlineData("tuple-element", "local 'pair'")]
    [InlineData("value-parameter", "parameter 'p'")]
    [InlineData("element-of-stack-memory", "stackalloc memory")]
    public void AReferenceReturnedToFrameStorageIsRefusedAtTheReturnedValue(string shape, string origin)
    {
        var x = Local("x", f.Integer);
        var alias = new LocalVariable("alias", f.Integer) { IsRef = true, IsReadonly = shape == "readonly-alias-of-a-local" };
        var tuple = new TupleType([f.Integer, f.Integer]);
        var pair = new LocalVariable("pair", tuple);
        var st = Local("st", f.Span);
        var body = shape switch
        {
            "local" => HandBuiltModel.Block(Declare(x, HandBuiltModel.Literal(f.Integer, 1L)), Return(Ref(x, 37), isRef: true)),
            "alias-of-a-local" or "readonly-alias-of-a-local" => HandBuiltModel.Block(
                Declare(x, HandBuiltModel.Literal(f.Integer, 1L)), Declare(alias, Ref(x)), Return(Ref(alias, 37), isRef: true)),
            "tuple-element" => HandBuiltModel.Block(Declare(pair, null), Return(Member(Ref(pair), tuple.PositionalFields[0], 37), isRef: true)),
            "value-parameter" => HandBuiltModel.Block(Return(Ref(Parameter("p", f.Integer), 37), isRef: true)),
            _ => HandBuiltModel.Block(Declare(st, f.Stackalloc()), Return(f.Element(Ref(st), 37), isRef: true)),
        };

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0268", $"it refers to {origin},");
    }

    [Theory]
    [InlineData("alias-of-a-class-field")]
    [InlineData("alias-of-a-ref-parameter")]
    [InlineData("static-field")]
    [InlineData("element-of-a-span-parameter")]
    public void AReferenceReturnedToStorageThatOutlivesTheCallIsAdmitted(string shape)
    {
        var alias = Local("alias", f.Integer, isRef: true);
        var body = shape switch
        {
            "alias-of-a-class-field" => HandBuiltModel.Block(
                Declare(alias, Member(Ref(Parameter("box", f.Box)), f.Value)), Return(Ref(alias), isRef: true)),
            "alias-of-a-ref-parameter" => HandBuiltModel.Block(
                Declare(alias, Ref(Parameter("p", f.Integer, byRef: true))), Return(Ref(alias), isRef: true)),
            "static-field" => HandBuiltModel.Block(Return(new FieldReferenceExpression(HandBuiltModel.Node(), f.Shared), isRef: true)),
            _ => HandBuiltModel.Block(Return(f.Element(Ref(Parameter("s", f.Span))), isRef: true)),
        };

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    [Fact]
    public void FrameBoundValuesUsedWithinTheFrameAreAdmitted()
    {
        var st = Local("st", f.Span);
        var other = Local("other", f.Span);
        var h = Local("h", f.Holder);
        var heap = Local("heap", f.Holder);
        var body = HandBuiltModel.Block(
            Declare(st, f.Stackalloc()),
            Declare(other, f.Stackalloc()),
            Declare(h, f.NewHolder(Ref(st))),
            Run(Assign(Member(Ref(h), f.Data), Ref(other))),
            Run(Call(f.Put, Ref(h), 0, Ref(other))),
            Declare(heap, f.NewHolder(Ref(Parameter("p", f.Span)))),
            Run(Call(f.Look, Ref(heap), 0, Ref(st))),
            Return(Ref(heap)));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    [Fact]
    public void AValueThatIsNotALocationDoesNotHaveAReferentLifetime()
    {
        var body = HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Integer, 5L), isRef: true));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    [Theory]
    [InlineData("swapped")]
    [InlineData("replaced")]
    public void StackMemoryStoredByAnExchangeWhereItOutlivesTheFrameIsRefusedAtTheValue(string form)
    {
        var st = Local("st", f.Span);
        var p = Parameter("p", f.Span);
        Expression exchange = form == "swapped"
            ? new SwapExpression(HandBuiltModel.Node(), Ref(p), Ref(st, 37), f.Model.Type("Void"))
            : new ReplaceExpression(HandBuiltModel.Node(), Ref(p), Ref(st, 37), f.Span);

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(Declare(st, f.Stackalloc()), Run(exchange))), "MIST0266", "cannot be stored in parameter 'p':");
    }

    [Fact]
    public void TwoStackSpansOfOneFrameAreSwapped()
    {
        var st = Local("st", f.Span);
        var other = Local("other", f.Span);
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(other, f.Stackalloc()), Run(new SwapExpression(HandBuiltModel.Node(), Ref(st), Ref(other), f.Model.Type("Void"))));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    private Block LoopReturningItsVariable(bool stackBacked)
    {
        var matches = new StructType("Matches", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var enumerate = new Method("Enumerate", matches, [new Parameter("s", f.Span)], new MemberModifiers { IsStatic = true });
        var st = Local("st", f.Span);
        var match = Local("match", f.Holder);
        var source = stackBacked ? Ref(st) : Ref(Parameter("p", f.Span));
        var loop = new ForEachStatement(match, Call(enumerate, null, 0, source), HandBuiltModel.Block(Return(Ref(match, 37))));

        return HandBuiltModel.Block(Declare(st, f.Stackalloc()), loop);
    }

    private static void AssertSite(IReadOnlyList<Diagnostic> diagnostics, string expected, string message)
    {
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(expected, diagnostic.Number.Value);
        Assert.Contains(message, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }
}