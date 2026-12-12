using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class TupleLiteralClosingProofTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly LocalVariable n;
    private readonly LocalVariable m;

    public TupleLiteralClosingProofTests()
    {
        n = new LocalVariable("n", slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));
        m = new LocalVariable("m", slots.Refinements.Between(slots.Int, 11L, 19L, "Small"));
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
    }

    public static TheoryData<bool> Targets { get; } = [false, true];

    private IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(analyzer, HandBuiltModel.Block(statements));
    }

    private LocalDeclarationStatement Declared(LocalVariable made, LocalVariable written, bool inUnion)
    {
        var ofMade = slots.Capture(made, slots.Int);
        var ofWritten = slots.Capture(written, slots.Int);
        var interner = slots.Refinements.Built.Interner;
        var tuple = interner.GetOrCreateTupleType([slots.Closed(ring, ofWritten.Value), slots.Int]);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, ofMade.Value), [], null, [], []) { Captures = [ofMade] };
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [creation, slots.Refinements.Literal(1L)], [null, null], tuple) { IsTargetTyped = !inUnion };
        var target = inUnion ? interner.GetOrCreateUnionType([tuple, slots.Refinements.String]) : tuple;

        return HandBuiltSlots.Declare(new LocalVariable("t", target), literal, ofWritten);
    }

    private LocalDeclarationStatement Nested(LocalVariable made, LocalVariable written)
    {
        var ofMade = slots.Capture(made, slots.Int);
        var ofWritten = slots.Capture(written, slots.Int);
        var interner = slots.Refinements.Built.Interner;
        var tuple = interner.GetOrCreateTupleType([slots.Closed(ring, ofWritten.Value), slots.Int]);
        var outer = interner.GetOrCreateTupleType([tuple, slots.Int]);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, ofMade.Value), [], null, [], []) { Captures = [ofMade] };
        var inner = new TupleLiteralExpression(HandBuiltModel.Node(), [creation, slots.Refinements.Literal(1L)], [null, null], tuple);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [inner, slots.Refinements.Literal(2L)], [null, null], outer);

        return HandBuiltSlots.Declare(new LocalVariable("t", interner.GetOrCreateUnionType([outer, slots.Refinements.String])), literal, ofWritten);
    }

    [Fact]
    public void AnElementOfATupleLiteralNestedInAUnionsTupleIsProvenAgainstItsDeclaredElement()
    {
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), Nested(n, m)));

        Assert.Equal("MIST0627", refused.Number.Value);
        Assert.Contains("'Ring<n>' is not proven to be 'Ring<m>'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Analyze(new RefinementAnalyzer(), Nested(m, m)));
        Assert.Empty(Analyze(new AssignabilityAnalyzer(), Nested(n, m)));
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void ATupleLiteralsElementTypedByTheDeclaredTupleIsProvenAgainstItsDeclaredElement(bool inUnion)
    {
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), Declared(n, m, inUnion)));

        Assert.Equal("MIST0627", refused.Number.Value);
        Assert.Contains("'Ring<n>' is not proven to be 'Ring<m>': 'n' is not proven to lie in 'int >= 11 and <= 19' (fails when n >= 20)", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Analyze(new RefinementAnalyzer(), Declared(m, m, inUnion)));
        Assert.Empty(Analyze(new RefinementAnalyzer(), HandBuiltRefinements.If(slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(m)), Declared(n, m, inUnion))));
        Assert.Empty(Analyze(new AssignabilityAnalyzer(), Declared(n, m, inUnion)));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void ACallMeetsTupleLiteralElementsByTheSameEqualityAsScalarArguments(bool inUnion, bool nested, bool switched)
    {
        var source = new LocalVariable("m", slots.Int);
        var destination = new LocalVariable("k", slots.Int);
        var captured = slots.Capture(destination, slots.Int);
        var closed = slots.Closed(ring, captured.Value);
        var scalar = Call(Make(source), WithUnion(closed, inUnion), captured);
        var made = Make(source);
        Expression element = switched
            ? PatternFragments.Switch(HandBuiltRefinements.Read(source), closed, PatternFragments.Arm(new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), made))
            : made;
        var tuple = Tuple(element, closed, nested);
        var literal = Call(tuple, WithUnion(tuple.Type, inUnion), captured);

        AssertSameRefusal(scalar, literal);

        var equal = slots.Refinements.Binary(HandBuiltRefinements.Read(source), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(destination));
        Assert.Empty(Analyze(new RefinementAnalyzer(), HandBuiltRefinements.If(equal, scalar, literal)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructorMeetsTupleLiteralElementsByTheSameEqualityAsScalarArguments(bool withInitializer)
    {
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", slots.Int);
        var destination = new LocalVariable("k", slots.Int);
        var captured = slots.Capture(destination, slots.Int);
        var source = new LocalVariable("m", slots.Int);
        var closed = slots.Closed(ring, captured.Value);
        var tuple = Tuple(Make(source), closed, nested: false);
        var scalar = construct(Make(source), closed);
        var literal = construct(tuple, tuple.Type);

        AssertSameRefusal(scalar, literal);
        var equal = slots.Refinements.Binary(HandBuiltRefinements.Read(source), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(destination));
        Assert.Empty(Analyze(new RefinementAnalyzer(), HandBuiltRefinements.If(equal, scalar, literal)));

        Statement construct(Expression argument, IMistType expected)
        {
            var constructor = new Constructor("Box", box, [new Parameter("value", expected)], new MemberModifiers());
            var initializer = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Tag", slots.Refinements.Literal(1L), slots.Int);
            var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(box, captured.Value), [argument], constructor, withInitializer ? [initializer] : [], [expected])
            {
                Captures = [captured],
            };
            return HandBuiltRefinements.Evaluate(creation);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AFieldWriteMeetsTupleLiteralElementsByTheSameEqualityAsScalarWrites(bool isStatic, bool replace)
    {
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", slots.Int);
        var source = new LocalVariable("m", slots.Int);
        var destination = new LocalVariable("k", slots.Int);
        var captured = slots.Capture(destination, slots.Int);
        var closed = slots.Closed(ring, captured.Value);
        var declared = slots.Closed(ring, box.TypeParametersList[0]);
        var tuple = Tuple(Make(source), closed, nested: false);
        var scalar = write(Make(source), closed, declared);
        var literal = write(tuple, tuple.Type, slots.Refinements.Built.Interner.GetOrCreateTupleType([declared, slots.Int]));

        AssertSameRefusal(scalar, literal);
        var equal = slots.Refinements.Binary(HandBuiltRefinements.Read(source), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(destination));
        Assert.Empty(Analyze(new RefinementAnalyzer(), HandBuiltRefinements.If(equal, scalar, literal)));

        Statement write(Expression value, IMistType targetType, IMistType declaredType)
        {
            var owner = slots.Closed(box, captured.Value);
            var field = new Field("Value", declaredType, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = box };
            var storage = new LocalVariable("box", owner);
            Expression receiver = isStatic
                ? new TypeReferenceExpression(HandBuiltModel.Node(), owner)
                : HandBuiltRefinements.Read(storage);
            var target = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, targetType, member: new FieldResult(field, owner, []))
            {
                Captures = isStatic ? [captured] : [],
            };
            Expression written = replace
                ? new ReplaceExpression(HandBuiltModel.Node(), target, value, targetType)
                : new AssignmentExpression(HandBuiltModel.Node(), target, value, targetType);
            var writeStatement = HandBuiltRefinements.Evaluate(written);
            if(isStatic)
            {
                return writeStatement;
            }

            var creation = new NewExpression(HandBuiltModel.Node(), owner, [], null, [], []) { Captures = [captured] };
            return HandBuiltModel.Block(HandBuiltSlots.Declare(storage, creation), writeStatement);
        }
    }

    [Fact]
    public void ADeclaredTupleLiteralMeetsPlainIntCapturesByRefinement()
    {
        var source = new LocalVariable("m", slots.Int);
        var destination = new LocalVariable("k", slots.Int);

        Assert.Empty(Analyze(new RefinementAnalyzer(), Declared(source, destination, inUnion: false)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AReplacementChecksTheEvaluatedDestinationUnderEachSwitchArmsFacts(bool tuple, bool changesDestination)
    {
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", slots.Int);
        var source = new LocalVariable("m", slots.Int);
        var destination = new LocalVariable("k", slots.Int);
        var capture = slots.Capture(destination, slots.Int);
        var owner = slots.Closed(box, capture.Value);
        var interner = slots.Refinements.Built.Interner;
        var declaredSlot = slots.Closed(ring, box.TypeParametersList[0]);
        var actualSlot = slots.Closed(ring, capture.Value);
        var declared = tuple ? interner.GetOrCreateTupleType([declaredSlot, slots.Int]) : (IMistType)declaredSlot;
        var actual = tuple ? interner.GetOrCreateTupleType([actualSlot, slots.Int]) : (IMistType)actualSlot;
        var field = new Field("Value", declared, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), owner);
        var storage = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, actual, member: new FieldResult(field, owner, [])) { Captures = [capture] };
        var equal = slots.Refinements.Binary(HandBuiltRefinements.Read(source), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(destination));
        var other = slots.Refinements.Literal(1L);
        Expression second = changesDestination
            ? new AssignmentExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(destination), other, slots.Int)
            : other;
        var made = Make(source);
        var fallback = Make(destination);
        var switched = PatternFragments.Switch(HandBuiltRefinements.Read(source), actual,
            PatternFragments.Arm(new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), tuple ? pack(made, second) : made, equal),
            PatternFragments.Arm(new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), tuple ? pack(fallback, other) : fallback));
        var replace = new ReplaceExpression(HandBuiltModel.Node(), storage, switched, actual);

        var diagnostics = Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(replace));
        if(changesDestination)
        {
            Assert.Equal("MIST0626", Assert.Single(diagnostics).Number.Value);
        }
        else
        {
            Assert.Empty(diagnostics);
        }

        TupleLiteralExpression pack(Expression first, Expression next)
        {
            return new TupleLiteralExpression(HandBuiltModel.Node(), [first, next], [null, null], actual);
        }
    }

    private NewExpression Make(LocalVariable source)
    {
        var captured = slots.Capture(source, slots.Int);
        return new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, captured.Value), [], null, [], []) { Captures = [captured] };
    }

    private TupleLiteralExpression Tuple(Expression value, IMistType expected, bool nested)
    {
        var interner = slots.Refinements.Built.Interner;
        var type = interner.GetOrCreateTupleType([expected, slots.Int]);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [value, slots.Refinements.Literal(1L)], [null, null], type);
        return nested ? Tuple(literal, type, nested: false) : literal;
    }

    private IMistType WithUnion(IMistType type, bool inUnion)
    {
        return inUnion ? slots.Refinements.Built.Interner.GetOrCreateUnionType([type, slots.Refinements.String]) : type;
    }

    private Statement Call(Expression argument, IMistType expected, SlotCapture captured)
    {
        var result = slots.Refinements.Built.Type("Void");
        var method = new Method("Take", result, [new Parameter("value", expected)], new MemberModifiers { IsStatic = true });
        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), method, [captured.Value]);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [argument], result, method, [expected]) { Captures = [captured] };
        return HandBuiltRefinements.Evaluate(call);
    }

    private void AssertSameRefusal(Statement scalar, Statement literal)
    {
        var control = Assert.Single(Analyze(new RefinementAnalyzer(), scalar));
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), literal));

        Assert.Equal("MIST0626", control.Number.Value);
        Assert.Equal(control.Number, refused.Number);
        Assert.Equal(control.Message, refused.Message);
    }
}