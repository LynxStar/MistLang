using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class IntrinsicBaseTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType root = Struct("Source");
    private readonly StructType child = Struct("Child");
    private readonly Field storage;

    public IntrinsicBaseTests()
    {
        root.Modifiers = new MemberModifiers { IsIntrinsic = true };
        child.BaseType = root;
        storage = new Field("payload", root, default, default) { DeclaringType = root };
    }

    [Fact]
    public void AForwardedCallUsesTheStoredPlaceAndPassesTheInputOnce()
    {
        var number = model.Type("Int32");
        var method = new Method("Offset", number, [new Parameter("by", number)], root.Modifiers) { DeclaringType = root };
        var target = MethodKey.Plain(method);
        var request = TestRequests.Create(method, Block(), TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), model.Type("Boolean"), number, receiver: child) with
        {
            ForwardTo = (target, storage),
        };

        var body = BodyLowering.Lower(request);

        Assert.True(body.Block.Statements is [Declare { Initial: Call }, Return]);
        var call = Assert.IsType<Call>(Assert.IsType<Declare>(body.Block.Statements[0]).Initial);
        Assert.Equal(target, call.Target);
        Assert.Same(storage, Assert.IsType<MemberPlace>(call.Receiver).Field);
        Assert.Same(Assert.Single(body.Parameters), Assert.IsType<LocalValue>(Assert.Single(call.Arguments).Value).Local);
    }

    [Fact]
    public void AForwardedGetterReadsThePropertyOfTheStoredValue()
    {
        var number = model.Type("Int32");
        var property = new Property("Size", number, root.Modifiers) { DeclaringType = root };
        var method = new MemberBody(property, property.Name, number, root.Modifiers) { DeclaringType = root };
        var target = MethodKey.Plain(method);
        var request = TestRequests.Create(method, Block(), TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), model.Type("Boolean"), number, receiver: child) with
        {
            ForwardTo = (target, storage),
        };

        var body = BodyLowering.Lower(request);

        Assert.True(body.Block.Statements is [Declare { Initial: GetProperty { Receiver: MemberPlace place, Target: var key } }, Return]
            && place.Field == storage && key == target);
    }

    [Fact]
    public void AReadAndWriteUseTheIndexerOnTheChildOfAClosedSequence()
    {
        var f = new LifetimeFragments();
        var parent = new ConstructedType(f.Model.Type("Span<,>"), [f.Int32, new UnknownValueType(f.Int32)]);
        child.BaseType = parent;
        var input = new Parameter("items", child);
        IndexExpression access(int position)
        {
            return new IndexExpression(Node(), LifetimeFragments.Ref(input), Literal(f.Int32, position), f.Int32)
            {
                ReceiverPath = [parent],
            };
        }

        var write = new AssignmentExpression(Node(), access(0), access(1), f.Int32);
        var block = Block(LifetimeFragments.Run(write));
        var method = f.Function("Copy", block, input);
        var request = TestRequests.Create(method, block, TypeSubstitution.Empty, LifetimePlan.Empty, new([]), f.Boolean, f.Int32);

        var steps = BodyLowering.Lower(request).Block.Statements;

        Assert.True(steps is [.., Declare { Initial: Read { Place: ElementPlace read } }, Store { Target: ElementPlace target }]
            && read.Holder.Type == child && target.Holder.Type == child);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BaseConstructionStoresTheWholeResultWithoutReadingAFieldOfIt(bool declared)
    {
        var number = model.Type("Int32");
        var target = new Constructor(root.Name, root, [new Parameter("input", number)], root.Modifiers) { DeclaringType = root };
        var chain = new Constructor(child.Name, child, [], default)
        {
            DeclaringType = child,
            ChainedConstructor = declared ? target : null,
            ChainKind = ConstructorChainKind.Base,
            Body = Block(),
        };
        if(declared)
        {
            chain.ChainArgumentsList.Add(Literal(number, 4));
        }

        var parent = new MemberTable(root, null, [new(storage, root, null)], [], [], []) { WholeValue = storage };
        var writer = new MemberTable(child, parent, parent.Fields, [], [], []);
        var request = TestRequests.Create(chain, chain.Body, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), model.Type("Boolean"), number, receiver: child, writer: writer);

        var body = BodyLowering.Lower(request);

        Assert.True(body.Block.Statements is [Declare first, Store { Target: MemberPlace place, Value: LocalValue value }]
            && place.Field == storage && first.Local == value.Local);
        var initial = Assert.IsType<Declare>(body.Block.Statements[0]).Initial;
        if(declared)
        {
            Assert.Same(target, Assert.IsType<Construct>(initial).Target?.Declaration);
        }
        else
        {
            Assert.True(initial is StorageDefault or Construct { Target: null });
        }
    }
}