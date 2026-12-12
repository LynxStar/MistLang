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