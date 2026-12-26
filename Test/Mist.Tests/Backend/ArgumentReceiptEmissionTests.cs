using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ArgumentReceiptEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable box;

    public ArgumentReceiptEmissionTests()
    {
        box = new LocalVariable("box", f.Holder);
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Relevant, false, true)]
    [InlineData(TypeParameterConstraintKind.Relevant, true, true)]
    [InlineData(TypeParameterConstraintKind.Class, false, false)]
    public void AGenericParameterReleasesWhatItReceivesOnlyWhenItsTypeIsRelevant(TypeParameterConstraintKind constraint, bool optional, bool releases)
    {
        var emitted = EmittedMethod(Generic(constraint, optional));

        Assert.Equal(releases, emitted.Contains("MistOwnership.Released(value);", StringComparison.Ordinal));
    }

    [Fact]
    public void ADisciplineSlotLeavesItsReleaseToTheContainerThatStoresIt()
    {
        var store = Generic(TypeParameterConstraintKind.Relevant, optional: false, projected: OwnershipKind.Unrestricted);

        Assert.DoesNotContain("Released", EmittedMethod(store), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGenericParameterThatMayHoldAnAliasReleasesOnlyWhatItWasGiven(bool property)
    {
        var take = Generic(TypeParameterConstraintKind.Relevant, optional: false);
        var type = f.Optional(f.Shared);
        var read = Slot(property, type);
        var caller = Hosted(Run(Invoke(take, type, read())), Run(Invoke(take, type, Emptied(read()))));

        var (emitted, callee) = Emit(caller, writer => MethodEmitter.Emit(take, emitReadonly: false, writer, new DiagnosticBag()));

        Assert.Matches(@"Take.*Read<.*>\(box\.\w+, false\)[^\n]*\n.*Take\(MistConstruction\.Begin\(out var \w+\), MistExchange\.Replace", emitted);
        Assert.Matches(@"var (?<state>\S+) = ǀconstructionCall\.HasArgument\(0, value\);[\s\S]*finally[\s\S]*if \(\k<state>\) \{ MistOwnership\.Released\(value\); \}", callee);
    }

    [Fact]
    public void AnotherDeclarationOfTheSameGenericSlotAlsoAsksForTheState()
    {
        var declared = Generic(TypeParameterConstraintKind.Relevant, optional: false);
        var answering = Generic(TypeParameterConstraintKind.Relevant, optional: false);
        var type = f.Optional(f.Shared);
        var caller = Hosted(Run(Invoke(declared, type, Slot(false, type)())));

        var (_, callee) = Emit(caller, writer => MethodEmitter.Emit(answering, emitReadonly: false, writer, new DiagnosticBag()));

        Assert.Contains("HasArgument(0, value)", callee, StringComparison.Ordinal);
    }

    [Fact]
    public void AStatedLastArgumentTakesOverWhatTheCallerHeldForTheCall()
    {
        var take = Generic(TypeParameterConstraintKind.Relevant, optional: false, null, new Parameter("other", f.Shared));
        var caller = Hosted(Run(Invoke(take, f.Shared, Made(f.Shared), Slot(true, f.Shared)())));

        var (emitted, _) = Emit(caller, _ => { });

        Assert.Matches(@"Take.*Taken\(\w+ = new .*Shared\(\), ref (?<held>\w+)\).*Handed<.*>\(.*Argument\(1, .*Read<.*>\(box\.\w+, false\).*, ref \k<held>\)", emitted);
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, true, true)]
    [InlineData(OwnershipKind.Unrestricted, false, true)]
    [InlineData(OwnershipKind.Borrowed, true, false)]
    public void AnAccessorReleasesTheIndexItTakesByValue(OwnershipKind ownership, bool block, bool releases)
    {
        var writer = new CSharpWriter();

        IndexerEmitter.Emit(Taking(ownership, block), emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag());

        Assert.Equal(releases ? 3 : 1, writer.ToString().Split("key?.Drop();", StringSplitOptions.None).Length);
        Assert.DoesNotContain("Receive()", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIndexStatesWhetherItIsAnAliasAndTheAccessorAsks(bool property)
    {
        var indexer = Taking(OwnershipKind.Unrestricted, block: true);
        var read = Slot(property, f.Optional(f.Shared));
        var caller = Hosted(Declare(f.Local("first", f.Int32), Access(indexer, read())), Declare(f.Local("second", f.Int32), Access(indexer, Emptied(read()))));

        var (emitted, accessors) = Emit(caller, writer => IndexerEmitter.Emit(indexer, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag()));

        Assert.Matches(@"sink\[MistConstruction\.PassToClr\(MistConstruction\.Read<.*>\(box\.\w+, false\)\)\.Value\]", emitted);
        Assert.Matches(@"sink\[MistConstruction\.PassToClr\(MistConstruction\.Read<.*>\(MistExchange\.Replace.*, true\)\)\.Value\]", emitted);
        Assert.Matches(@"get[\s\S]*Receive\(\);[\s\S]*var (?<state>\S+) = \w+\.HasArgument\(0, key\);[\s\S]*finally[\s\S]*if \(\k<state>\) \{ key\?\.Drop\(\); \}", accessors);
    }

    [Fact]
    public void ADisplacedIndexIsHeldUntilTheSetterIsEntered()
    {
        var indexer = Taking(OwnershipKind.Unrestricted, block: true);
        var result = new ResultModel();
        var attempt = new Method("Attempt", result.Result(f.Int32, result.Text), [], new MemberModifiers { IsStatic = true });
        var later = result.Propagate(f.Call(attempt), attempt.ReturnType);
        var target = Access(indexer, Emptied(Slot(false, f.Optional(f.Shared))()));
        var caller = Hosted(Run(new AssignmentExpression(HandBuiltModel.Node(), target, later, f.Int32)));

        var (emitted, _) = Emit(caller, _ => { });

        Assert.Matches(@"Replace[^\n]*, ref (?<held>\w+)\)[\s\S]*Attempt\(\)[\s\S]*\w+\[.*\] = MistOwnership\.Handed\(.*, ref \k<held>\);[\s\S]*finally[\s\S]*if \(\k<held>\)[\s\S]*\.Drop\(\);", emitted);
    }

    [Fact]
    public void AReadModifyWriteLendsItsIndexToBothAccessors()
    {
        var target = Access(Taking(OwnershipKind.Unrestricted, block: true), Made(f.Shared));
        var update = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1), f.Int32, null, IncrementForm.None);

        var (emitted, _) = Emit(Hosted(Run(update)), _ => { });

        Assert.Matches(@"sink\[.*PassToClr\(.*Taken\(\w+ = new .*Shared\(\), ref (?<held>\w+)\), false\)\)\.Value\] \+= 1;[\s\S]*finally[\s\S]*if \(\k<held>\)[\s\S]*\.Drop\(\);", emitted);
    }

    [Fact]
    public void AReadModifyWriteKeepsAnIndexOnlyWhereItHoldsAReference()
    {
        var mixed = f.Model.Interner.GetOrCreateUnionType([f.Shared, f.Coin(), f.Void]);
        var give = new Method("Give", mixed, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var update = new CompoundAssignmentExpression(HandBuiltModel.Node(), Access(Taking(OwnershipKind.Unrestricted, block: true, mixed), f.Call(give)),
            BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1), f.Int32, null, IncrementForm.None);

        var (emitted, _) = Emit(Hosted(Run(update)), _ => { });

        Assert.Matches(@"TakenReference\((?<held>\w+) = [^\n]*Give\([^\n]*, \k<held>\.Payload, ref (?<flag>\w+)\)[\s\S]*finally[\s\S]*if \(\k<flag>\)", emitted);
    }

    [Fact]
    public void AGenericParameterFilledWithAUnionAsksAboutTheObjectTheUnionHolds()
    {
        var take = Generic(TypeParameterConstraintKind.Relevant, optional: false);
        var type = f.Optional(f.Shared);
        var caller = Hosted(Run(Invoke(take, type, Slot(false, type)())));
        using var unions = HeldUnions.Enter(take.TypeParametersList);

        var (_, callee) = Emit(caller, writer => MethodEmitter.Emit(take, emitReadonly: false, writer, new DiagnosticBag()));

        Assert.Matches(@"HasArgument\(0, [\w.:]*MistUnion\.Held\(value\)\)", callee);
        Assert.True(HeldUnions.Used);
    }

    [Fact]
    public void AFreshOpenArgumentIsHeldUntilTheCallIsEntered()
    {
        var open = f.Open();
        var give = new Method("Give", open, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var take = new Method("Accept", f.Void, [new Parameter("value", open), new Parameter("count", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var caller = Hosted(Run(f.Call(take, f.Call(give), f.Call(f.Risky))));

        var (emitted, _) = Emit(caller, _ => { });

        Assert.Matches(@"Taken\((?<held>\w+) = [^\n]*Give\([^\n]*, ref (?<flag>\w+)\)[^\n]*Handed[^\n]*Risky\([^\n]*ref \k<flag>\)[\s\S]*finally[\s\S]*if \(\k<flag>\)[\s\S]*Released\(\k<held>\)", emitted);
    }

    private Method Generic(TypeParameterConstraintKind constraint, bool optional, OwnershipKind? projected = null, params Parameter[] later)
    {
        var open = new TypeParameter("T", 0, new Scope(f.Sink.Scope), null) { ProjectedOwnership = projected };
        open.ConstraintsList.Add(new KeywordConstraint(constraint));
        var take = new Method("Take", f.Void, [new Parameter("value", optional ? f.Optional(open) : open), .. later], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        take.TypeParametersList.Add(open);
        f.Sink.MethodsList.Add(take);
        return take;
    }

    private Indexer Taking(OwnershipKind ownership, bool block, IMistType? key = null)
    {
        var one = HandBuiltModel.Literal(f.Int32, 1);
        return new Indexer(f.Int32, [Owned("key", key ?? f.Optional(f.Shared), ownership)], default)
        {
            DeclaringType = f.Sink,
            DeclarationNode = HandBuiltModel.Node(),
            Getter = block ? new PropertyAccessor { Body = HandBuiltModel.Block(Return(one)) } : new PropertyAccessor { ExpressionBody = one },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
    }

    private IndexExpression Access(Indexer indexer, Expression index)
    {
        return new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("sink", f.Sink)), index, f.Int32)
        {
            Indexer = indexer,
            ParameterType = indexer.ParametersList[0].Type,
        };
    }

    private static ReplaceExpression Emptied(Expression slot)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, slot.Type), slot.Type);
    }

    private InvocationExpression Invoke(Method method, IMistType closed, params Expression[] passed)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), f.Sink), method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, passed, method.ReturnType, method, [closed, .. passed.Skip(1).Select(argument => argument.Type)]);
    }

    private Func<MemberAccessExpression> Slot(bool property, IMistType type)
    {
        if(property)
        {
            var automatic = new Property("Kept", type, default)
            {
                DeclaringType = f.Holder,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            f.Holder.PropertiesList.Add(automatic);
            return () => new MemberAccessExpression(HandBuiltModel.Node(), Ref(box), automatic.Name, type, member: new PropertyResult(automatic, f.Holder, []));
        }

        var field = new Field("Kept", type, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(field);
        return () => new MemberAccessExpression(HandBuiltModel.Node(), Ref(box), field.Name, type, member: new FieldResult(field, f.Holder, []));
    }

    private Method Hosted(params Statement[] statements)
    {
        var caller = f.Function("Caller", HandBuiltModel.Block(statements));
        f.Sink.MethodsList.Add(caller);
        return caller;
    }

    private (string Caller, string Receiver) Emit(Method caller, Action<CSharpWriter> receive)
    {
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var replaced = ReplacedProperties.Enter(f.Model.Model);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var receiver = new CSharpWriter();
        receive(receiver);
        return (EmittedMethod(caller), receiver.ToString());
    }
}