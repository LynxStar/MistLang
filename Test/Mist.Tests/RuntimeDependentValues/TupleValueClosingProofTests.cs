using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class TupleValueClosingProofTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly LocalVariable n;
    private readonly LocalVariable m;

    public TupleValueClosingProofTests()
    {
        n = new LocalVariable("n", slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));
        m = new LocalVariable("m", slots.Refinements.Between(slots.Int, 11L, 19L, "Small"));
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
    }

    public static TheoryData<bool> Depths { get; } = [false, true];

    private IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(analyzer, HandBuiltModel.Block(statements));
    }

    private IMistType Tuple(IMistType element, bool nested)
    {
        var interner = slots.Refinements.Built.Interner;
        var pair = interner.GetOrCreateTupleType([element, slots.Int]);

        return nested ? interner.GetOrCreateTupleType([pair, slots.Int]) : pair;
    }

    private LocalDeclarationStatement Held(LocalVariable made, bool nested, out LocalVariable held)
    {
        var ofMade = slots.Capture(made, slots.Int);
        var closing = slots.Closed(ring, ofMade.Value);
        var creation = new NewExpression(HandBuiltModel.Node(), closing, [], null, [], []) { Captures = [ofMade] };
        Expression literal = new TupleLiteralExpression(HandBuiltModel.Node(), [creation, slots.Refinements.Literal(1L)], [null, null], Tuple(closing, nested: false));

        if(nested)
        {
            literal = new TupleLiteralExpression(HandBuiltModel.Node(), [literal, slots.Refinements.Literal(2L)], [null, null], Tuple(closing, nested: true));
        }

        held = new LocalVariable("t", Tuple(closing, nested));

        return HandBuiltSlots.Declare(held, literal);
    }

    private LocalDeclarationStatement Entering(LocalVariable held, LocalVariable written, bool nested, bool inUnion = true)
    {
        var ofWritten = slots.Capture(written, slots.Int);
        var tuple = Tuple(slots.Closed(ring, ofWritten.Value), nested);
        var target = inUnion ? slots.Refinements.Built.Interner.GetOrCreateUnionType([tuple, slots.Refinements.String]) : tuple;

        return HandBuiltSlots.Declare(new LocalVariable("b", target), HandBuiltRefinements.Read(held), ofWritten);
    }

    [Theory]
    [MemberData(nameof(Depths))]
    public void ATupleValueEntersAUnionsTupleWhoseSlotsAdmitWhatItsOwnDo(bool nested)
    {
        var made = Held(m, nested, out var held);
        var alike = new LocalVariable("k", m.Type);

        Assert.Empty(Analyze(new RefinementAnalyzer(), made, Entering(held, m, nested)));
        Assert.Empty(Analyze(new AssignabilityAnalyzer(), made, Entering(held, m, nested)));
        Assert.Empty(Analyze(new RefinementAnalyzer(), made, Entering(held, alike, nested)));
    }

    [Theory]
    [MemberData(nameof(Depths))]
    public void ATupleValueDoesNotEnterAUnionsTupleOfAWiderClosing(bool nested)
    {
        var made = Held(m, nested, out var held);
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), made, Entering(held, n, nested)));

        Assert.Equal("MIST0640", refused.Number.Value);
        Assert.Contains("'Ring<m>' is not proven to be 'Ring<n>': 'm' and 'n' are not proven identical", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Analyze(new AssignabilityAnalyzer(), made, Entering(held, n, nested)));
    }

    [Theory]
    [MemberData(nameof(Depths))]
    public void ATupleValueWhoseSlotIsNotProvenToFitTheUnionsTupleIsRefusedAsTheLiteralIs(bool nested)
    {
        var wide = Held(n, nested, out var ofRange);
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), wide, Entering(ofRange, m, nested)));

        Assert.Equal("MIST0641", refused.Number.Value);
        Assert.Contains("'Ring<n>' is not proven to be 'Ring<m>': 'n' is not proven to lie in 'int >= 11 and <= 19'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Analyze(new AssignabilityAnalyzer(), wide, Entering(ofRange, m, nested)));
    }

    [Theory]
    [MemberData(nameof(Depths))]
    public void ATupleValueMadeBeforeItsVariableIsReassignedIsRefused(bool nested)
    {
        var made = Held(n, nested, out var held);
        var reassigned = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(n), slots.Refinements.Literal(15L)));
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), made, reassigned, Entering(held, n, nested)));

        Assert.Equal("MIST0641", refused.Number.Value);
        Assert.Contains("'Ring<n>' is not proven to be 'Ring<15>': 'n' is not proven to lie in 'int == 15'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void ACallMeetsItsOwnSlotAgainstTheHeldTupleElement(bool nested, bool sameValue)
    {
        var made = Held(m, nested, out var held);
        var requested = sameValue ? m : new LocalVariable("k", m.Type);
        var call = Take(held, requested, nested);

        var diagnostics = Analyze(new RefinementAnalyzer(), made, HandBuiltRefinements.Evaluate(call));

        if(sameValue)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal("MIST0640", Assert.Single(diagnostics).Number.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallUsesTheTupleCopiedBeforeALaterArgumentWritesItsElement(bool sameValueAtEvaluation)
    {
        var other = new LocalVariable("k", m.Type);
        var made = Held(sameValueAtEvaluation ? m : other, nested: false, out var held);
        var receiver = HandBuiltRefinements.Read(held);
        var field = Assert.IsType<TupleType>(held.Type).PositionalFields[0];
        var element = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, held.Type, []));
        var capture = slots.Capture(sameValueAtEvaluation ? other : m, slots.Int);
        var replacement = new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, capture.Value), [], null, [], []) { Captures = [capture] };
        var laterArgument = HandBuiltRefinements.Assign(element, replacement);
        var call = Take(held, m, nested: false, laterArgument);

        var diagnostics = Analyze(new RefinementAnalyzer(), made, HandBuiltRefinements.Evaluate(call));

        if(sameValueAtEvaluation)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal("MIST0640", Assert.Single(diagnostics).Number.Value);
        }
    }

    private InvocationExpression Take(LocalVariable held, LocalVariable requested, bool nested, Expression? laterArgument = null)
    {
        var stated = slots.Capture(requested, slots.Int);
        var taken = slots.Refinements.Built.Interner.GetOrCreateUnionType([Tuple(slots.Closed(ring, stated.Value), nested), slots.Refinements.String]);
        List<Parameter> parameters = laterArgument is null ? [new Parameter("b", taken)] : [new Parameter("b", taken), new Parameter("later", laterArgument.Type)];
        IReadOnlyList<Expression> arguments = laterArgument is null ? [HandBuiltRefinements.Read(held)] : [HandBuiltRefinements.Read(held), laterArgument];
        var method = new Method("Take", slots.Refinements.Built.Type("Void"), parameters, new MemberModifiers { IsStatic = true });
        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), method, [stated.Value]);

        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, method.ReturnType, method, parameters.Select(parameter => parameter.Type).ToList()) { Captures = [stated] };
    }

    [Fact]
    public void ATupleValueMeetingATupleOutsideAUnionIsLeftToTheTupleConversion()
    {
        var made = Held(m, nested: false, out var held);
        var refused = Assert.Single(Analyze(new AssignabilityAnalyzer(), made, Entering(held, m, nested: false, inUnion: false)));

        Assert.Equal("MIST0157", refused.Number.Value);
        Assert.Empty(Analyze(new RefinementAnalyzer(), made, Entering(held, m, nested: false, inUnion: false)));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void ATupleFitSkipsOnlyTheElementSlotAlreadyRefusedAtItsDeclaration(bool refusedSource, bool nested, bool independentFit)
    {
        var nonnegative = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var forwarded = slots.Dependent("N");
        var refused = slots.Closed(nonnegative, forwarded);
        var valid = slots.Closed(nonnegative, slots.Literal(3));
        var interner = slots.Refinements.Built.Interner;
        var left = slots.Capture(m, slots.Int);
        var right = independentFit ? slots.Capture(n, slots.Int) : left;
        var sourceType = interner.GetOrCreateTupleType([Tuple(refusedSource ? refused : valid, nested), slots.Closed(ring, left.Value)]);
        var targetType = interner.GetOrCreateTupleType([Tuple(refusedSource ? valid : refused, nested), slots.Closed(ring, right.Value)]);
        var source = new LocalVariable("source", sourceType) { DeclarationNode = HandBuiltModel.Node() };
        var target = new LocalVariable("target", interner.GetOrCreateUnionType([targetType, slots.Refinements.String])) { DeclarationNode = HandBuiltModel.Node() };
        var written = HandBuiltModel.Node();
        written.Parent = refusedSource ? source.DeclarationNode : target.DeclarationNode;
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(nonnegative, [forwarded], written);
        var store = HandBuiltSlots.Declare(target, HandBuiltRefinements.Read(source), independentFit ? [left, right] : [left]);

        var diagnostics = Analyze(new RefinementAnalyzer(), new LocalDeclarationStatement(source, null), store);

        string[] expected = independentFit ? ["MIST0279", "MIST0640"] : ["MIST0279"];
        Assert.Equal(expected, diagnostics.Select(each => each.Number.Value).Order());
    }
}