using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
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

/// <summary>
/// Closings over a readonly stampable struct, judged by the refinement analyzer over hand-built bodies
/// (runtime-dependent-values Requirement 6, last paragraph). The flow records no facts for the struct, so a name
/// stands for the types it was written with, and only the same value relates two slots where Requirement 8.4
/// needs them equal.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyStampableClosingFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType point;
    private readonly MemberType marker;
    private readonly LocalVariable p;
    private readonly LocalVariable q;
    private int position = 100;

    public ReadonlyStampableClosingFlowTests()
    {
        var int32 = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true, IsReadonly = true } };
        point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = true } };
        point.FieldsList.Add(new Field("X", int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = point });
        point.FieldsList.Add(new Field("Y", int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = point });
        marker = HandBuiltSlots.Generic(HandBuiltModel.Class("Marker<>"), "P", point);
        p = new LocalVariable("p", point);
        q = new LocalVariable("q", point);
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }

    private SlotCapture Capture(LocalVariable value)
    {
        position++;
        return new SlotCapture(value.Name, point, point, HandBuiltRefinements.Read(value, position), position);
    }

    private NewExpression Create(LocalVariable value)
    {
        var capture = Capture(value);
        return new NewExpression(HandBuiltModel.Node(), slots.Closed(marker, capture.Value), [], null, [], []) { Captures = [capture] };
    }

    private (LocalVariable Local, LocalDeclarationStatement Declaration) Created(LocalVariable value, string name)
    {
        var creation = Create(value);
        var local = new LocalVariable(name, creation.Type);
        return (local, new LocalDeclarationStatement(local, creation));
    }

    private ExpressionStatement Combine(LocalVariable first, LocalVariable second)
    {
        position++;
        var slot = marker.TypeParametersList[0];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(first), slot.Name, point, member: new TypeResult(slot));
        var capture = new SlotCapture("a.P", point, point, read, position);
        var inferred = slots.Closed(marker, capture.Value);
        var method = new Method("Combine", slots.Int, [new Parameter("a", inferred), new Parameter("b", inferred)], new MemberModifiers());

        return HandBuiltRefinements.Evaluate(new InvocationExpression(
            HandBuiltModel.Node(), slots.Refinements.Literal(0L), [HandBuiltRefinements.Read(first), HandBuiltRefinements.Read(second)], slots.Int, method, [inferred, inferred])
        {
            Captures = [capture],
        });
    }

    [Fact]
    public void TwoClosingsOverOneUnchangedVariableAreProvenEqualWhereOneParameterBindsBoth()
    {
        var (a, declaredA) = Created(p, "a");
        var (b, declaredB) = Created(p, "b");

        Assert.Empty(Analyze(declaredA, declaredB, Combine(a, b)));
    }

    [Fact]
    public void TwoClosingsOverTwoVariablesAreRefusedWithNoOrderingInTheirCase()
    {
        var (a, declaredA) = Created(p, "a");
        var (b, declaredB) = Created(q, "b");

        var refused = Assert.Single(Analyze(declaredA, declaredB, Combine(a, b)));

        Assert.Equal("MIST0626", refused.Number.Value);
        Assert.EndsWith("'q' and 'a.P' are not proven identical.", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoClosingsAcrossAReassignmentOfTheirVariableAreRefused()
    {
        var (a, declaredA) = Created(p, "a");
        var (b, declaredB) = Created(p, "b");
        var reassigned = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(p), HandBuiltRefinements.Read(q)));

        var refused = Assert.Single(Analyze(declaredA, reassigned, declaredB, Combine(a, b)));

        Assert.Equal("MIST0626", refused.Number.Value);
    }

    [Fact]
    public void AClosingOfAnotherVariableFitsAWrittenClosingByTheTypesEachWasWrittenWith()
    {
        var right = new LocalVariable("r", HandBuiltModel.Refined(point, "Right"));
        LocalDeclarationStatement declare(LocalVariable written, LocalVariable created)
        {
            var capture = Capture(written);
            return HandBuiltSlots.Declare(new LocalVariable("x", slots.Closed(marker, capture.Value)), Create(created), capture);
        }

        Assert.Empty(Analyze(declare(p, q)));
        Assert.Empty(Analyze(declare(p, right)));
        Assert.Equal("MIST0626", Assert.Single(Analyze(declare(right, p))).Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClosingFitsARefinementNameOnlyWithProof(bool proven)
    {
        var right = HandBuiltModel.Refined(point, "Right");
        var narrow = HandBuiltModel.Refined(right, "UpperRight");
        var source = proven ? new LocalVariable("r", narrow) : p;
        var argument = new RefinementArgument(point, right, point);
        var target = new LocalVariable("x", slots.Closed(marker, argument));

        var diagnostics = Analyze(new LocalDeclarationStatement(target, Create(source)));

        if(proven)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal("MIST0627", Assert.Single(diagnostics).Number.Value);
        }
    }

    [Fact]
    public void ThePatternBindingAndItsScrutineeProveTheSlotReadOnlyOnThePassingPath()
    {
        var right = PointWithPositiveField("Right", 0);
        var upper = PointWithPositiveField("Upper", 1);
        var subject = new LocalVariable("subject", slots.Closed(marker, new UnknownValueType(point)));
        var bound = new LocalVariable("bound", slots.Closed(marker, new RefinementArgument(point, right, point)));
        var test = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(subject),
            new TypeTestPattern(HandBuiltModel.Node(), bound.Type, bound), slots.Refinements.Bool);
        var slot = marker.TypeParametersList[0];
        var copy = new LocalVariable("copy", point);
        var read = SlotReads.Read(HandBuiltRefinements.Read(bound), slot);
        var original = SlotReads.Read(HandBuiltRefinements.Read(subject), slot);

        Assert.Empty(Analyze(HandBuiltRefinements.If(test,
            new LocalDeclarationStatement(copy, read),
            new LocalDeclarationStatement(new LocalVariable("fromCopy", right), HandBuiltRefinements.Read(copy)),
            new LocalDeclarationStatement(new LocalVariable("fromSubject", right), original),
            new LocalDeclarationStatement(new LocalVariable("narrowed", bound.Type), HandBuiltRefinements.Read(subject)))));
        Assert.Equal("MIST0272", Assert.Single(Analyze(HandBuiltRefinements.If(test,
            new LocalDeclarationStatement(new LocalVariable("unrelated", upper), read)))).Number.Value);
        Assert.Equal("MIST0272", Assert.Single(Analyze(HandBuiltRefinements.If(test),
            new LocalDeclarationStatement(new LocalVariable("outside", right), original))).Number.Value);
        Assert.Equal("MIST0627", Assert.Single(Analyze(HandBuiltRefinements.If(test),
            new LocalDeclarationStatement(new LocalVariable("outside", bound.Type), HandBuiltRefinements.Read(subject)))).Number.Value);
    }

    [Fact]
    public void TestingTheStoredValueProvesItsNamedClosing()
    {
        var right = PointWithPositiveField("Right", 0);
        var cell = new LocalVariable("cell", slots.Closed(marker, new UnknownValueType(point)));
        var read = SlotReads.Read(HandBuiltRefinements.Read(cell), marker.TypeParametersList[0]);

        Assert.Empty(Analyze(HandBuiltRefinements.If(TestsRight(read, right), Narrow(cell, right))));
    }

    [Fact]
    public void TestingAnUnchangedCopyProvesTheStoredValue()
    {
        var right = PointWithPositiveField("Right", 0);
        var cell = new LocalVariable("cell", slots.Closed(marker, new UnknownValueType(point)));
        var read = SlotReads.Read(HandBuiltRefinements.Read(cell), marker.TypeParametersList[0]);
        var first = new LocalVariable("first", point);
        var second = new LocalVariable("second", point);
        var copied = new LocalDeclarationStatement(first, read);
        var copiedAgain = new LocalDeclarationStatement(second, HandBuiltRefinements.Read(first));
        var test = TestsRight(HandBuiltRefinements.Read(second), right);

        Assert.Empty(Analyze(copied, copiedAgain, HandBuiltRefinements.If(test, Narrow(cell, right))));
    }

    [Fact]
    public void TestingAnOverwrittenCopyCannotProveTheStoredValue()
    {
        var right = PointWithPositiveField("Right", 0);
        var type = slots.Closed(marker, new UnknownValueType(point));
        var cell = new LocalVariable("cell", type);
        var other = new LocalVariable("other", type);
        var saved = new LocalVariable("saved", point);
        var slot = marker.TypeParametersList[0];
        var copied = new LocalDeclarationStatement(saved, SlotReads.Read(HandBuiltRefinements.Read(cell), slot));
        var overwrite = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(saved), SlotReads.Read(HandBuiltRefinements.Read(other), slot)));
        var test = TestsRight(HandBuiltRefinements.Read(saved), right);

        var diagnostic = Assert.Single(Analyze(copied, overwrite, HandBuiltRefinements.If(test, Narrow(cell, right))));
        Assert.Equal("MIST0627", diagnostic.Number.Value);
    }

    [Fact]
    public void GuardsOnDifferentCopiesProveTheStoredValueAfterTheirPathsJoin()
    {
        var right = PointWithPositiveField("Right", 0);
        var cell = new LocalVariable("cell", slots.Closed(marker, new UnknownValueType(point)));
        var flag = HandBuiltRefinements.Read(new LocalVariable("flag", slots.Refinements.Bool));
        var slot = marker.TypeParametersList[0];

        Block guarded(string name)
        {
            var copy = new LocalVariable(name, point);
            var read = SlotReads.Read(HandBuiltRefinements.Read(cell), slot);
            var test = TestsRight(HandBuiltRefinements.Read(copy), right);
            return HandBuiltModel.Block(new LocalDeclarationStatement(copy, read),
                HandBuiltRefinements.If(slots.Refinements.Not(test), new ReturnStatement(null, null)));
        }

        var split = new IfStatement(flag, guarded("first"), guarded("second"));

        Assert.Empty(Analyze(HandBuiltRefinements.Evaluate(HandBuiltRefinements.Read(cell)), split, Narrow(cell, right)));
    }

    [Fact]
    public void BothConjunctsProveTheirNamedClosingOnThePassingPath()
    {
        var right = PointWithPositiveField("Right", 0);
        var upper = PointWithPositiveField("Upper", 1);
        var cell = new LocalVariable("cell", slots.Closed(marker, new UnknownValueType(point)));
        var read = SlotReads.Read(HandBuiltRefinements.Read(cell), marker.TypeParametersList[0]);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), upper, [TestsRight(read, right).Pattern, TestsRight(read, upper).Pattern]);
        var test = new IsPatternExpression(HandBuiltModel.Node(), read, conjunction, slots.Refinements.Bool);

        Assert.Empty(Analyze(HandBuiltRefinements.If(test, Narrow(cell, right), Narrow(cell, upper))));
        var failed = HandBuiltRefinements.If(slots.Refinements.Not(test), Narrow(cell, right));
        Assert.Equal("MIST0627", Assert.Single(Analyze(failed)).Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADisjunctionProvesOnlyTheNamedRefinementSharedByItsAlternatives(bool shared)
    {
        var right = PointWithPositiveField("Right", 0);
        var upper = PointWithPositiveField("Upper", 1);
        var other = shared ? HandBuiltModel.Refined(right, "UpperRight") : upper;
        var cell = new LocalVariable("cell", slots.Closed(marker, new UnknownValueType(point)));
        var read = SlotReads.Read(HandBuiltRefinements.Read(cell), marker.TypeParametersList[0]);
        var disjunction = new DisjunctionPattern(HandBuiltModel.Node(), point, [TestsRight(read, right).Pattern, TestsRight(read, other).Pattern]);
        var test = new IsPatternExpression(HandBuiltModel.Node(), read, disjunction, slots.Refinements.Bool);
        var diagnostics = Analyze(HandBuiltRefinements.If(test, Narrow(cell, right)));

        if(shared)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal("MIST0627", Assert.Single(diagnostics).Number.Value);
        }
    }

    [Fact]
    public void TestingTheUnchangedCaptureSourceProvesTheStoredValue()
    {
        var right = PointWithPositiveField("Right", 0);
        var (cell, created) = Created(p, "cell");

        Assert.Empty(Analyze(created, HandBuiltRefinements.If(TestsRight(HandBuiltRefinements.Read(p), right), Narrow(cell, right))));
    }

    [Fact]
    public void AGuardOnAnotherSlotOrOnAnOverwrittenReceiverCannotProveTheClosing()
    {
        var right = PointWithPositiveField("Right", 0);
        var type = slots.Closed(marker, new UnknownValueType(point));
        var cell = new LocalVariable("cell", type);
        var other = new LocalVariable("other", type);
        var slot = marker.TypeParametersList[0];
        var wrongSlot = TestsRight(SlotReads.Read(HandBuiltRefinements.Read(other), slot), right);
        var correctSlot = TestsRight(SlotReads.Read(HandBuiltRefinements.Read(cell), slot), right);
        var replace = HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(cell), HandBuiltRefinements.Read(other)));

        Assert.Equal("MIST0627", Assert.Single(Analyze(HandBuiltRefinements.If(wrongSlot, Narrow(cell, right)))).Number.Value);
        Assert.Equal("MIST0627", Assert.Single(Analyze(HandBuiltRefinements.If(correctSlot, replace, Narrow(cell, right)))).Number.Value);
    }

    [Fact]
    public void ASlotGuardCannotProveTheClosingAfterAnUnprovenPathJoins()
    {
        var right = PointWithPositiveField("Right", 0);
        var cell = new LocalVariable("cell", slots.Closed(marker, new UnknownValueType(point)));
        var read = SlotReads.Read(HandBuiltRefinements.Read(cell), marker.TypeParametersList[0]);

        var diagnostic = Assert.Single(Analyze(HandBuiltRefinements.If(TestsRight(read, right)), Narrow(cell, right)));
        Assert.Equal("MIST0627", diagnostic.Number.Value);
    }

    [Fact]
    public void AClosingPatternWithARefinedCaptureProvesTheStoredSlotRead()
    {
        var right = PointWithPositiveField("Right", 0);
        var example = new LocalVariable("example", right);
        var capture = Capture(example);
        var source = new LocalVariable("source", UnknownType.Instance);
        var cell = new LocalVariable("cell", slots.Closed(marker, new UnknownValueType(point)));
        var bound = new LocalVariable("bound", slots.Closed(marker, capture.Value));
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), bound.Type, bound) { Captures = [capture] };
        var test = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(source), pattern, slots.Refinements.Bool);
        var testCell = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(cell), pattern, slots.Refinements.Bool);
        var read = SlotReads.Read(HandBuiltRefinements.Read(bound), marker.TypeParametersList[0]);

        Assert.Empty(Analyze(HandBuiltRefinements.If(test, new LocalDeclarationStatement(new LocalVariable("proof", right), read))));
        Assert.Empty(Analyze(HandBuiltRefinements.If(testCell, Narrow(cell, right))));
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, false, "MIST0279")]
    [InlineData(false, true, null)]
    public void ForwardingToARefinedSlotUsesTheGuardOrDeclaredRefinement(bool guarded, bool declared, string? diagnostic)
    {
        var right = PointWithPositiveField("Right", 0);
        var caller = HandBuiltSlots.Generic(HandBuiltModel.Class("Caller<>"), "Q", declared ? right : point);
        var forwarded = caller.TypeParametersList[0];
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Requires<>"), "P", right);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(target, forwarded), [], null, [], null);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [forwarded], creation.Node, boundIn: new TypeScope(null, caller));
        var use = HandBuiltRefinements.Evaluate(creation);
        var subject = new TypeReferenceExpression(HandBuiltModel.Node(), forwarded);
        var diagnostics = guarded ? Analyze(HandBuiltRefinements.If(TestsRight(subject, right), use)) : Analyze(use);

        if(diagnostic is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal(diagnostic, Assert.Single(diagnostics).Number.Value);
        }
    }

    private IsPatternExpression TestsRight(Expression subject, RefinedType right)
    {
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), right, null);
        return new IsPatternExpression(HandBuiltModel.Node(), subject, pattern, slots.Refinements.Bool);
    }

    private LocalDeclarationStatement Narrow(LocalVariable source, RefinedType right)
    {
        var type = slots.Closed(marker, new RefinementArgument(point, right, point));
        return new LocalDeclarationStatement(new LocalVariable("narrow", type), HandBuiltRefinements.Read(source));
    }

    private RefinedType PointWithPositiveField(string name, int ordinal)
    {
        var type = HandBuiltModel.Refined(point, name);
        var field = point.FieldsList[ordinal];
        var positive = slots.Refinements.Compare(field.Type, ComparisonKind.GreaterThan, 0L);
        type.Predicate = PatternFragments.Members(point, null, PatternFragments.On(field, point, positive));
        return type;
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, false, "MIST0627")]
    [InlineData(true, true, "MIST0626")]
    public void AForwardedSlotUsesItsDomainForDirectRefinementConversions(bool proven, bool nested, string? diagnostic)
    {
        var right = HandBuiltModel.Refined(point, "Right");
        var forwarded = new TypeParameter("Q", 0, new Scope(null), null) { IsDependent = true, Domain = proven ? right : point };
        var sourceType = slots.Closed(marker, forwarded);
        var targetType = slots.Closed(marker, new RefinementArgument(point, right, point));

        if(nested)
        {
            var box = HandBuiltModel.Class("Box<>");
            box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
            sourceType = slots.Closed(box, sourceType);
            targetType = slots.Closed(box, targetType);
        }

        var source = HandBuiltRefinements.Read(new LocalVariable("source", sourceType));
        var diagnostics = Analyze(new LocalDeclarationStatement(new LocalVariable("target", targetType), source));

        if(diagnostic is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal(diagnostic, Assert.Single(diagnostics).Number.Value);
        }
    }
}