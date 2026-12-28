using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class AccessorTests
{
    private readonly LifetimeFragments f = new();

    private List<LoweredStatement> Steps(Expression expression, Parameter receiver)
    {
        var method = new Method("Update", f.Int32, [receiver], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = Block(LifetimeFragments.Return(expression)),
        };
        var request = TestRequests.Create(method, method.Body, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), f.Boolean, f.Int32, unit: f.Void);
        return BodyLowering.Lower(request).Block.Statements;
    }

    [Fact]
    public void ConsumingAProjectionStillReadsItsField()
    {
        var parameter = new Parameter("projection", f.Box);
        var field = new Field("Payload", f.Int32, default, default) { DeclaringType = f.Box };
        var access = new MemberAccessExpression(Node(), LifetimeFragments.Ref(parameter), field.Name, field.Type,
            member: new FieldResult(field, f.Box, []))
        { MovesReceiver = true };

        var steps = Steps(access, parameter);

        Assert.Contains(steps, step => step is Declare { Initial: Read { Place: MemberPlace member } } && member.Field == field);
    }

    [Fact]
    public void CompoundIndexerSharesReceiverAndIndexAcrossTheIncomingCall()
    {
        var parameter = new Parameter("box", f.Box);
        var indexer = new Indexer(f.Int32, [new Parameter("key", f.Int32)], default)
        {
            DeclaringType = f.Box,
            Getter = new() { ExpressionBody = Literal(f.Int32, 0) },
            Setter = new() { Body = Block() },
        };
        var target = new IndexExpression(Node(), LifetimeFragments.Ref(parameter), f.Call(f.Risky), f.Int32) { Indexer = indexer };
        var update = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, f.Call(f.Risky), f.Int32, null, IncrementForm.None);

        var steps = Steps(update, parameter);

        Assert.True(steps is [Declare { Initial: Copy }, Declare { Initial: Call }, Declare { Initial: Call get },
            Declare { Initial: Call }, Declare { Initial: BinaryOperation, Local: var result },
            Evaluate { Operation: Call set }, Return { Value: LocalValue returned }]
            && get.Receiver == set.Receiver && get.Arguments[0].Value == set.Arguments[0].Value
            && set.Arguments[1].Value is LocalValue stored && stored.Local == result && returned.Local == result);
    }

    [Fact]
    public void PostfixStoreUsesOneReturnedAddressAndYieldsTheSavedValue()
    {
        var parameter = new Parameter("box", f.Box);
        var property = new Property("Cell", f.Int32, new MemberModifiers { IsRef = true })
        {
            DeclaringType = f.Box,
            Getter = new() { Body = Block() },
        };
        var target = new MemberAccessExpression(Node(), LifetimeFragments.Ref(parameter), property.Name, f.Int32,
            member: new PropertyResult(property, f.Box, []));
        var update = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, Literal(f.Int32, 1), f.Int32, null, IncrementForm.Postfix);

        var steps = Steps(update, parameter);

        Assert.True(steps is [Declare { Initial: Copy }, Declare { Initial: GetProperty, Local: { Passing: ArgumentPassing.Reference } alias },
            Declare { Initial: Read { Place: LocalPlace source }, Local: var old }, Declare { Initial: BinaryOperation },
            Store { Target: LocalPlace destination }, Return { Value: LocalValue result }]
            && alias == source.Local && alias == destination.Local && result.Local == old);
    }

    [Fact]
    public void AnAutomaticPropertyThatOwnsItsValueUsesTheReplacingSetter()
    {
        var parameter = new Parameter("box", f.Box);
        var property = new Property("Item", f.Shared, default)
        {
            DeclaringType = f.Box,
            Getter = new() { IsAuto = true },
            Setter = new() { IsAuto = true },
        };
        var target = new MemberAccessExpression(Node(), LifetimeFragments.Ref(parameter), property.Name, property.Type,
            member: new PropertyResult(property, f.Box, []));
        var assignment = new AssignmentExpression(Node(), target, f.New(1, f.Shared), property.Type);
        var body = Block(new ExpressionStatement(assignment));
        var method = new Method("Store", f.Void, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = body };
        var request = TestRequests.Create(method, body, TypeSubstitution.Empty, LifetimePlan.Empty, new([]), f.Boolean, f.Int32, unit: f.Void);

        var steps = BodyLowering.Lower(request).Block.Statements;

        var call = Assert.IsType<Call>(Assert.Single(steps.OfType<Evaluate>()).Operation);
        var setter = Assert.IsType<MemberBody>(call.Target.Declaration);
        Assert.Same(property, setter.SetterFor);
        Assert.False(setter.Automatic);
        Assert.NotNull(setter.Body);
    }

    [Fact]
    public void ReplaceReadsBackingStorageAfterTheIncomingValue()
    {
        var parameter = new Parameter("box", f.Box);
        var property = new Property("Count", f.Int32, default)
        {
            DeclaringType = f.Box,
            Getter = new() { IsAuto = true },
            Setter = new() { IsAuto = true },
        };
        var target = new MemberAccessExpression(Node(), LifetimeFragments.Ref(parameter), property.Name, f.Int32,
            member: new PropertyResult(property, f.Box, []));

        var steps = Steps(new ReplaceExpression(Node(), target, f.Call(f.Risky), f.Int32), parameter);

        Assert.True(steps is [Declare { Initial: Call }, Declare { Initial: Copy },
            Declare { Initial: Read { Place: MemberPlace { Storage: true } location }, Local: var old },
            Store store, Return { Value: LocalValue result }]
            && location.Property == property && location == store.Target && result.Local == old);
    }

    [Fact]
    public void AnIndexerReadingASharedFieldLeavesItsReleaseWithTheContainer()
    {
        var box = new Parameter("box", f.Box);
        var field = new Field("Held", f.Shared, default, default) { DeclaringType = f.Box };
        var read = new MemberAccessExpression(Node(), LifetimeFragments.Ref(box), field.Name, f.Shared, member: new FieldResult(field, f.Box, []));
        var indexer = new Indexer(f.Int32, [new Parameter("item", f.Shared)], default)
        {
            DeclaringType = f.Box,
            Getter = new() { ExpressionBody = Literal(f.Int32, 0) },
        };
        var access = new IndexExpression(Node(), LifetimeFragments.Ref(box), read, f.Int32) { Indexer = indexer };

        var calls = Steps(access, box).OfType<Declare>().Select(step => step.Initial).OfType<Call>();

        Assert.Equal([0], Assert.Single(calls).Target.Retained.AsEnumerable());
    }
}