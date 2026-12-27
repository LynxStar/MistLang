using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using Conversion = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "1")]
public sealed class OperandOrderTests
{
    private readonly LifetimeFragments f = new();

    private List<LoweredStatement> Steps(Expression value, params Parameter[] inputs)
    {
        var method = new Method("Read", value.Type, [.. inputs], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = Block(LifetimeFragments.Return(value)),
        };
        var request = new BodyRequest(method, method.Body, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), f.Boolean, f.Int32, new());
        return BodyLowering.Lower(request).Block.Statements;
    }

    private Expression Pair(Expression first, Expression second)
    {
        var type = new TupleType([first.Type, second.Type]);
        var tuple = new TupleLiteralExpression(Node(), [first, second], [null, null], type);
        var pattern = new TuplePattern(Node(), [Equal(1), new CatchAllPattern(Node(), second.Type, null)], type, null, null);
        return new SwitchExpression(Node(), tuple, [new SwitchArm(Node(), pattern, null, Literal(f.Int32, 1)),
            new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), null, Literal(f.Int32, 0))], f.Int32);
    }

    private ComparisonPattern Equal(int n)
    {
        return new ComparisonPattern(Node(), f.Int32, ComparisonKind.Equal, Literal(f.Int32, n));
    }

    private Property Getter(MemberType owner)
    {
        return new Property("Reading", f.Int32, default)
        {
            DeclaringType = owner,
            Getter = owner is AbstractType ? new PropertyAccessor { IsAuto = true }
                : new PropertyAccessor { Body = Block(LifetimeFragments.Return(Literal(f.Int32, 1))) },
        };
    }

    private PropertyPattern Reads(Property getter, int n)
    {
        var owner = getter.DeclaringType!;
        var member = new PropertyResult(getter, owner, []);
        return new PropertyPattern(Node(), owner, [new PropertySubpattern(Node(), getter.Name, Equal(n), f.Int32, member)]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TupleRetainsFirstInputThroughTheSelectedConversion(bool implicitCall)
    {
        var first = new Parameter("n", f.Int32);
        var second = new Parameter("input", f.Box);
        var op = new CastOperator(f.Int32, second, implicitCall, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Box,
            Body = Block(LifetimeFragments.Return(Literal(f.Int32, 5))),
        };
        var target = new ConversionFunction(op, f.Box, f.Int32);
        Expression converted = implicitCall ? new ImplicitConversionExpression(Node(), LifetimeFragments.Ref(second), f.Int32, [target])
            : new CastExpression(Node(), LifetimeFragments.Ref(second), f.Int32, [target], f.Int32);

        var steps = Steps(Pair(LifetimeFragments.Ref(first), converted), first, second);

        Assert.True(steps is [Declare { Initial: Copy, Local: var saved }, Declare { Initial: Copy, Local: var source },
            Declare { Initial: Call { Target.Declaration: var called, Arguments: [{ Value: LocalValue argument }] } },
            Declare { Initial: null }, Declare { Initial: BinaryOperation { Left: LocalValue compared } }, ..]
            && called == op && argument.Local == source && compared.Local == saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FormattingFinishesAfterTheFirstReadAndBeforeTupleTests(bool interpolate)
    {
        var n = new Parameter("n", f.Int32);
        var input = new Parameter("value", f.Box);
        var text = f.Model.Type("String");
        Expression formatted = interpolate
            ? new InterpolatedStringExpression(Node(), [new InterpolatedStringText("p"), new InterpolatedStringHole(LifetimeFragments.Ref(input))], text)
            : new BinaryExpression(Node(), Literal(text, "p"), BinaryOperatorKind.Add, LifetimeFragments.Ref(input), text);

        var steps = Steps(Pair(LifetimeFragments.Ref(n), formatted), n, input);

        Assert.True(steps is [Declare { Initial: Copy { Value: LocalValue first } },
            Declare { Initial: Conversion { Kind: ConvertKind.Text, Value: LocalValue value }, Local: var rendered },
            Declare { Initial: BinaryOperation { Kind: BinaryOperatorKind.Concatenate, Right: LocalValue right } },
            Declare { Initial: null }, Declare { Initial: BinaryOperation { Kind: BinaryOperatorKind.Equal } }, ..]
            && first.Local.Origin == n && value.Local.Origin == input && right.Local == rendered);
    }

    [Fact]
    public void ATupleLiteralFixesALocalBeforeItsNextElementRuns()
    {
        var n = new Parameter("n", f.Int32);
        var type = new TupleType([f.Int32, f.Int32]);
        var tuple = new TupleLiteralExpression(Node(), [LifetimeFragments.Ref(n), f.Call(f.Risky)], [null, null], type);

        var steps = Steps(tuple, n);

        Assert.True(steps is [Declare { Initial: Copy { Value: LocalValue read }, Local: var saved }, Declare { Initial: Call, Local: var ran },
            Declare { Initial: Construct { Arguments: [{ Value: LocalValue first }, { Value: LocalValue second }] } }, Return]
            && read.Local.Origin == n && first.Local == saved && second.Local == ran);
    }

    [Fact]
    public void AReferenceArgumentStaysAPlaceAndFixesTheHolderItNames()
    {
        var cell = Class("Cell");
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = cell };
        cell.FieldsList.Add(count);
        var holder = new Parameter("holder", cell);
        var target = new Parameter("target", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted));
        var change = new Method("Change", f.Int32, [target, new Parameter("after", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var place = new MemberAccessExpression(Node(), LifetimeFragments.Ref(holder), "Count", f.Int32, member: new FieldResult(count, cell, []));

        var steps = Steps(f.Call(change, place, f.Call(f.Risky)), holder);

        Assert.True(steps is [Declare { Initial: Copy { Value: LocalValue read }, Local: var saved }, Declare { Initial: Call, Local: var ran },
            Declare { Initial: Call { Arguments: [{ Passing: ArgumentPassing.Reference, Value: MemberPlace { Holder: LocalValue named } }, { Value: LocalValue second }] } }, Return]
            && read.Local.Origin == holder && named.Local == saved && second.Local == ran);
    }

    private static ClassType FlatOwner()
    {
        var type = OwnedClass("Value");
        type.DerivedClone = new Method("Clone", type, [], default) { IsDerivedClone = true, DeclaringType = type };
        return type;
    }

    [Fact]
    public void ClassDefaultAndAllWrittenInputsPrecedeTheParameterCopy()
    {
        var type = FlatOwner();
        var input = new Parameter("input", type);
        var keep = new Method("Keep", f.Int32, [new Parameter("c", f.Box), LifetimeFragments.Owned("owner", type), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var initial = new DefaultExpression(Node(), f.Box);
        var copy = new CloneExpression(Node(), LifetimeFragments.Ref(input));

        var steps = Steps(f.Call(keep, initial, copy, f.Call(f.Risky)), input);

        Assert.True(steps is [Declare { Initial: Construct { Origin: var created } }, Declare { Initial: Copy, Local: var source },
            Declare { Initial: Call { Target.Declaration: var third } }, Declare { Initial: Clone { Value: LocalValue value }, Local: var cloned },
            Declare { Initial: Call { Arguments: [_, { Value: LocalValue passed }, _] } }, Return]
            && created == initial && third == f.Risky && value.Local == source && passed.Local == cloned);
    }

    [Fact]
    public void APatternGetterAndItsComparisonPrecedeTheCopyOfTheEarlierReference()
    {
        var type = FlatOwner();
        var input = new Parameter("input", type);
        var keep = new Method("Keep", f.Int32, [LifetimeFragments.Owned("owner", type), new Parameter("test", f.Boolean)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var test = new IsPatternExpression(Node(), LifetimeFragments.Ref(input), Reads(Getter(type), 1), f.Boolean);

        var steps = Steps(f.Call(keep, new CloneExpression(Node(), LifetimeFragments.Ref(input)), test), input);

        Assert.True(steps is [Declare { Initial: Copy, Local: var source }, Declare { Initial: Copy }, Declare { Initial: GetProperty },
            Declare { Initial: BinaryOperation }, .., Declare { Initial: Clone { Value: LocalValue read } }, Declare { Initial: Call }, Return]
            && read.Local == source);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedArmsShareTheSameGuardedObservation(bool throughSlot)
    {
        MemberType owner = throughSlot ? new AbstractType("Source", "Probe", null, null, null) : f.Box;
        var input = new Parameter("input", owner);
        var getter = Getter(owner);
        SwitchArm arm(int n)
        {
            return new SwitchArm(Node(), Reads(getter, n), null, Literal(f.Int32, n));
        }

        var selection = new SwitchExpression(Node(), LifetimeFragments.Ref(input), [arm(2), arm(1),
            new SwitchArm(Node(), new CatchAllPattern(Node(), owner, null), null, Literal(f.Int32, 0))], f.Int32);
        var steps = Steps(selection, input);

        var first = Assert.IsType<Branch>(steps[5]);
        var ready = Assert.IsType<Declare>(steps[3]).Local;
        var later = Assert.IsType<Branch>(steps[^2]).Otherwise!;
        var next = Assert.IsType<Branch>(later.Statements[1]);
        Assert.True(steps[4] is Declare { Initial: UnaryOperation { Operand: LocalValue initial } } && initial.Local == ready);
        Assert.True(later.Statements[0] is Declare { Initial: UnaryOperation { Operand: LocalValue repeated } } && repeated.Local == ready);
        foreach(var branch in new[] { first, next })
        {
            Assert.True(branch.Then.Statements is [Declare { Initial: GetProperty { Target.Owner: var target } },
                Store { Target: LocalPlace value }, Store { Target: LocalPlace flag, Value: Constant { Value: true } }]
                && target == owner && value.Local == ((Declare)steps[2]).Local && flag.Local == ready);
        }
    }

    [Fact]
    public void CountTestGuardsTheOrderedIndexerReads()
    {
        var input = new Parameter("input", f.Box);
        var indexer = new Indexer(f.Int32, [new Parameter("position", f.Int32)], default)
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { Body = Block(LifetimeFragments.Return(Literal(f.Int32, 7))) },
        };
        var list = new ListPattern(Node(), [new(Equal(7), false, f.Int32), new(Equal(8), false, f.Int32)], f.Box)
        {
            CountMember = new PropertyResult(Getter(f.Box), f.Box, []),
            Indexer = indexer,
        };

        var steps = Steps(new IsPatternExpression(Node(), LifetimeFragments.Ref(input), list, f.Boolean), input);

        Assert.True(steps is [Declare { Initial: Copy }, Declare { Initial: GetProperty },
            Declare { Initial: BinaryOperation { Right: Constant { Value: 2 } } }, Declare, Branch, Return]);
        var items = ((Branch)steps[4]).Then.Statements;
        Assert.True(items is [Declare { Initial: Call { Arguments: [{ Value: Constant { Value: 0 } }] } }, Declare { Initial: BinaryOperation },
            Declare, Branch { Then.Statements: [Declare { Initial: Call { Arguments: [{ Value: Constant { Value: 1 } }] } }, ..] }, ..]);
    }

    [Fact]
    public void IndexerReceiverIsSavedBeforeEvaluatingTheIndex()
    {
        var input = new Parameter("input", f.Box);
        var getter = new Indexer(f.Int32, [new Parameter("position", f.Int32)], default)
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { Body = Block(LifetimeFragments.Return(Literal(f.Int32, 7))) },
        };
        var index = new IndexExpression(Node(), LifetimeFragments.Ref(input), f.Call(f.Risky), f.Int32) { Indexer = getter };

        var steps = Steps(index, input);

        Assert.True(steps is [Declare { Initial: Copy, Local: var saved }, Declare { Initial: Call, Local: var position },
            Declare { Initial: Call { Receiver: LocalValue receiver, Arguments: [{ Value: LocalValue argument }] } }, Return]
            && receiver.Local == saved && argument.Local == position);
    }

    [Fact]
    public void ArrayLengthUsesTheResultOfTheArrayRead()
    {
        var array = new ConstructedType(f.Model.Type("Array<,>"), [f.Int32, new UnknownValueType(f.Int32)]);
        var source = new Method("Items", array, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var length = new MemberAccessExpression(Node(), f.Call(source), "Length", Refined(f.Int32));
        var sum = new BinaryExpression(Node(), length, BinaryOperatorKind.Add, f.Call(f.Risky), f.Int32);

        var steps = Steps(sum);

        Assert.True(steps is [Declare { Initial: Call, Local: var items }, Declare { Initial: ArrayLength { Array: LocalValue read } },
            Declare { Initial: Call }, Declare { Initial: BinaryOperation }, Return] && read.Local == items);
    }

    [Fact]
    public void CatchProtectsInvocationAfterFunctionAndArgumentEvaluation()
    {
        var error = Class("Error");
        var result = new ConstructedType(f.Model.Type("Result<,>"), [f.Int32, error]);
        var target = new Method("Work", f.Int32, [new Parameter("x", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var reference = new FunctionReferenceExpression(Node(), null, target, new FunctionType([f.Int32], f.Int32));
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), f.Risky), [reference, f.Call(f.Risky)], result, f.Risky, null)
        {
            CatchAdapter = new ClrCatchAdapter(new ResultTypes(result, f.Int32, error), false),
        };
        var union = new UnionType([f.Int32, error]);
        var property = new Property("Value", union, default) { DeclaringType = (MemberType)result.Definition };
        var payload = new MemberAccessExpression(Node(), call, "Value", union, member: new PropertyResult(property, result, []));
        var test = new TypeTestPattern(Node(), error, null, error) { UnionInput = union };

        var steps = Steps(new IsPatternExpression(Node(), payload, test, f.Boolean));

        Assert.True(steps is [Declare { Initial: MakeFunction { Function.Block.Statements: [Declare { Initial: Call }, Return] } },
            Declare { Initial: Call }, Declare { Initial: Attempt { Arguments.Count: 1 } },
            Declare { Initial: Conversion { Kind: ConvertKind.ResultValue } }, Declare { Initial: Test { Kind: TestKind.Holds } }, Return]);
    }
}