using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class FailureProvenanceTests
{
    private static readonly ClassType Plain = HandBuiltModel.Class("Plain");

    private readonly RecordedView view = new();
    private readonly FailureProvenance provenance;

    public FailureProvenanceTests()
    {
        provenance = new FailureProvenance(view, ErrorType.Instance, UnknownType.Instance);
    }

    [Fact]
    public void EveryShapeGivesItsInputsTheRoleItsMeaningAllows()
    {
        var exceptions = new Dictionary<OperationShape, (FailureRole First, FailureRole Later)>
        {
            [OperationShape.Coalesce] = (FailureRole.ThroughResultSlot, FailureRole.AnalysisOnly),
            [OperationShape.Replace] = (FailureRole.PriorOnly, FailureRole.Independent),
            [OperationShape.SpreadSourceRead] = (FailureRole.PriorOnly, FailureRole.PriorOnly),
        };
        foreach(var shape in new[]
        {
            OperationShape.RetainedError, OperationShape.LocalRead, OperationShape.Cast, OperationShape.As, OperationShape.AsyncLift,
            OperationShape.Clone, OperationShape.ExtensionPropertyAccess, OperationShape.ArrayCreation, OperationShape.TupleLiteral,
            OperationShape.AnonymousObject, OperationShape.Spread, OperationShape.Stackalloc, OperationShape.Range, OperationShape.InterpolatedString,
        })
        {
            exceptions.Add(shape, (FailureRole.AnalysisOnly, FailureRole.AnalysisOnly));
        }

        Assert.All(Enum.GetValues<OperationShape>(), shape =>
        {
            var operation = provenance.Describe(Operation(shape, Value(), Value()));
            var expected = exceptions.GetValueOrDefault(shape, (FailureRole.PriorAndAnalysis, FailureRole.PriorAndAnalysis));
            Assert.Equal(expected, (operation.RoleAt(0), operation.RoleAt(1)));
        });
    }

    [Fact]
    public void AReportedOperationAnswersWithoutReadingItsInputs()
    {
        var input = Value();
        var reported = Declaring(OperationShape.Creation, 1, 1, input);

        Assert.True(provenance.IsReported(reported));
        Assert.Equal([reported], view.Read);
    }

    [Fact]
    public void TheFirstFailedInputEndsTheWalkAndASoundSiblingDoesNot()
    {
        var sound = Value();
        var failed = Declaring(OperationShape.MethodReference, 1, 1);
        var unread = Value();
        var call = Operation(OperationShape.Invocation, sound, failed, unread);

        Assert.True(provenance.IsReported(call));
        Assert.Equal([call, sound, failed], view.Read);
    }

    [Fact]
    public void APendingInputEndsTheAnalysisWalkWhateverWasReportedBesideIt()
    {
        var failed = Declaring(OperationShape.MethodReference, 1, 1);
        var pending = Declaring(OperationShape.RetainedError, 1, 0);
        var unread = Value();
        var call = Operation(OperationShape.Invocation, failed, pending, unread);

        Assert.True(provenance.NeedsAnalysis(call));
        Assert.Equal([call, failed, pending], view.Read);
        Assert.True(provenance.IsReported(call));
    }

    [Theory]
    [InlineData(nameof(OperationShape.MethodGroup), 0, 0, false)]
    [InlineData(nameof(OperationShape.MethodGroup), 2, 1, false)]
    [InlineData(nameof(OperationShape.MethodGroup), 2, 2, true)]
    [InlineData(nameof(OperationShape.Creation), 2, 1, true)]
    public void AMethodGroupFailsOnlyWithEveryCandidate(string shape, int declarations, int failed, bool expected)
    {
        Assert.Equal(expected, provenance.IsReported(Declaring(Enum.Parse<OperationShape>(shape), declarations, failed)));
    }

    [Theory]
    [InlineData("error", true)]
    [InlineData("tuple", true)]
    [InlineData("union", true)]
    [InlineData("result", true)]
    [InlineData("parameter", true)]
    [InlineData("argument", true)]
    [InlineData("nested", true)]
    [InlineData("sound", false)]
    [InlineData("absent", false)]
    public void AFailedDeclarationReachesAnErrorAnywhereInItsType(string shape, bool expected)
    {
        var error = ErrorType.Instance;
        var list = HandBuiltModel.Class("List<>");
        IMistType? slot = shape switch
        {
            "error" => error,
            "tuple" => new TupleType([Plain, error]),
            "union" => new UnionType([Plain, error]),
            "result" => Function([Plain], error),
            "parameter" => Function([Plain, error], Plain),
            "argument" => new ConstructedType(list, [error]),
            "nested" => new TupleType([Plain, Function([new ConstructedType(list, [new TupleType([Plain, error])])], Plain)]),
            "sound" => new TupleType([Plain, Function([new ConstructedType(list, [Plain])], Plain)]),
            _ => null,
        };

        Assert.Equal(expected, provenance.InTypeSlot(slot, enclosingTypeFailed: true));
        Assert.False(provenance.InTypeSlot(slot, enclosingTypeFailed: false));
    }

    [Fact]
    public void ASlotWithoutAnErrorNeverAsksAboutItsSource()
    {
        Assert.False(provenance.InTypeSlot(Plain, Declaring(OperationShape.MethodReference, 1, 1)));
        Assert.Empty(view.Read);
    }

    [Theory]
    [InlineData(false, true, true, null, true)]
    [InlineData(false, true, true, "nothing", true)]
    [InlineData(false, true, true, "field", false)]
    [InlineData(false, true, false, null, false)]
    [InlineData(true, true, false, "field", true)]
    [InlineData(true, false, true, null, false)]
    public void AnAccessAwaitsAnalysisOnlyWhereNoRefusalCouldBeSpoken(
        bool conditional, bool errorType, bool unknownReceiver, string? member, bool expected)
    {
        LookupResult? found = member switch
        {
            "nothing" => new NotFoundResult(),
            "field" => new FieldResult(new Field("Kept", Plain, default, default), Plain, []),
            _ => null,
        };
        var receiver = Value(unknownReceiver ? UnknownType.Instance : Plain);
        var access = Value(errorType ? ErrorType.Instance : Plain);
        view.Operations[access] = new BoundOperation(OperationShape.MemberAccess, [receiver], 1, 0, false).Reaching(found, conditional);

        Assert.Equal(expected, provenance.NeedsAnalysis(access));
        Assert.False(provenance.IsReported(access));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void OnlyAnInstanceCallDeclaredOnAnAbstractAwaitsAnalysis(bool isStatic, bool onAbstract, bool expected)
    {
        IMethod method = new Method("Run", Plain, [], new MemberModifiers { IsStatic = isStatic });
        IMistType declaring = onAbstract ? new AbstractType("IShape", "Probe", null, null, null) : Plain;
        var call = Value();
        view.Operations[call] = new BoundOperation(OperationShape.Invocation, [], 0, 0, false).Calling(method, declaring);

        Assert.Equal(expected, provenance.NeedsAnalysis(call));
    }

    [Fact]
    public void ARejectedNewtypeIsAReportedValueThroughItsConstructionToo()
    {
        var rejected = HandBuiltModel.Class("Broken<>");
        view.Rejected = rejected;

        Assert.True(provenance.IsReported(Value(rejected)));
        Assert.True(provenance.IsReported(Value(new ConstructedType(rejected, [Plain]))));
        Assert.False(provenance.IsReported(Value(new ConstructedType(HandBuiltModel.Class("List<>"), [rejected]))));
    }

    [Fact]
    public void AConstructionReadsAnEmptySpreadAtItsPlaceAndItsInitializerLast()
    {
        var node = HandBuiltModel.Node();
        var first = HandBuiltModel.Literal(Plain);
        var second = HandBuiltModel.Literal(Plain);
        var assigned = HandBuiltModel.Literal(Plain);
        var spread = new SpreadExpression(node, HandBuiltModel.Literal(Plain), Plain);
        var creation = new NewExpression(
            node, Plain, [first, second], null, [new ObjectInitializerAssignment(node, "Kept", assigned, Plain)], null)
        {
            EmptySpreads = [new EmptySpread(1, spread)],
        };

        Assert.Equal([first, spread, second, assigned], FailureDependency.Inputs(creation));
    }

    [Fact]
    public void ASwitchReadsEachGuardBeforeTheResultItAdmits()
    {
        var node = HandBuiltModel.Node();
        var scrutinee = HandBuiltModel.Literal(Plain);
        var guard = HandBuiltModel.Literal(Plain);
        var guarded = HandBuiltModel.Literal(Plain);
        var otherwise = HandBuiltModel.Literal(Plain);
        var any = new CatchAllPattern(node, Plain, null);
        var selection = new SwitchExpression(
            node, scrutinee, [new SwitchArm(node, any, guard, guarded), new SwitchArm(node, any, null, otherwise)], Plain);

        Assert.Equal([scrutinee, guard, guarded, otherwise], FailureDependency.Inputs(selection));
    }

    private static FunctionType Function(IReadOnlyList<IMistType> parameters, IMistType result)
    {
        return new FunctionType(parameters, result);
    }

    private static StubValue Value(IMistType? type = null)
    {
        return new StubValue(type ?? Plain);
    }

    private StubValue Operation(OperationShape shape, params StubValue[] operands)
    {
        return Declaring(shape, 0, 0, operands);
    }

    private StubValue Declaring(OperationShape shape, int declarations, int failed, params StubValue[] operands)
    {
        var value = Value();
        view.Operations[value] = new BoundOperation(shape, operands, declarations, failed, false);
        return value;
    }

    private sealed class StubValue(IMistType type) : IFailureValue
    {
        public IMistType Type { get; } = type;
    }

    private sealed class RecordedView : IFailureView
    {
        public Dictionary<IFailureValue, BoundOperation> Operations { get; } = new(ReferenceEqualityComparer.Instance);

        public List<IFailureValue> Read { get; } = [];

        public IMistType? Rejected { get; set; }

        BoundOperation IFailureView.Read(IFailureValue value)
        {
            Read.Add(value);
            return Operations.TryGetValue(value, out var operation) ? operation : new BoundOperation(OperationShape.Leaf, [], 0, 0, false);
        }

        public bool IsSourceRejected(IMistType candidate)
        {
            return ReferenceEquals(candidate, Rejected);
        }
    }
}