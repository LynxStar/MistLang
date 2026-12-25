using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LocalReceiverReachDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType owner = HandBuiltModel.Struct("Gauge");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAStructEnclosingTypeActivatesTheReach(bool isStruct)
    {
        var peek = Local("Peek", Integer, CloneFragments.Return(FieldOf(owner)));
        IMistType enclosing = isStruct ? owner : HandBuiltModel.Class("GaugeClass");

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(peek), enclosing);

        Assert.Equal(isStruct, reach is not null);
        Assert.Equal(isStruct, LocalReceiverReach.HasReceivers);
        Assert.Equal(isStruct, LocalReceiverReach.Contains(peek));
    }

    [Fact]
    public void ANestedEnterKeepsTheOuterReachUntilTheOuterScopeEnds()
    {
        var peek = Local("Peek", Integer, CloneFragments.Return(FieldOf(owner)));

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using(var outer = LocalReceiverReach.Enter(Declaring(peek), owner))
        {
            var inner = LocalReceiverReach.Enter(peek.Body!, owner);

            Assert.NotNull(outer);
            Assert.Null(inner);
            Assert.True(LocalReceiverReach.Contains(peek));

            inner?.Dispose();

            Assert.True(LocalReceiverReach.Contains(peek));
        }

        Assert.False(LocalReceiverReach.HasReceivers);
        Assert.False(LocalReceiverReach.Contains(peek));
    }

    [Fact]
    public void DisposingTheReachLetsTheNextBodyComputeItsOwn()
    {
        var first = Local("First", Integer, CloneFragments.Return(FieldOf(owner)));
        var second = Local("Second", Integer, CloneFragments.Return(FieldOf(owner)));

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        LocalReceiverReach.Enter(Declaring(first), owner)!.Dispose();
        using var next = LocalReceiverReach.Enter(Declaring(second), owner);

        Assert.NotNull(next);
        Assert.True(LocalReceiverReach.Contains(second));
        Assert.False(LocalReceiverReach.Contains(first));
    }

    [Fact]
    public void AStaticLocalFunctionNeverCarriesTheReceiver()
    {
        var pinned = new Method("Pinned", Integer, [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(CloneFragments.Return(FieldOf(owner))),
        };
        var sibling = Local("Sibling", Integer, CloneFragments.Return(FieldOf(owner)));
        var caller = Local("Caller", Integer, CloneFragments.Return(Call(pinned)));

        using var signatures = StructReceivers.Enter(LevelOf(pinned, ThisTier.Borrowed));
        using var reach = LocalReceiverReach.Enter(Declaring(pinned, sibling, caller), owner);

        Assert.False(LocalReceiverReach.Contains(pinned));
        Assert.False(LocalReceiverReach.Contains(caller));
        Assert.True(LocalReceiverReach.Contains(sibling));
    }

    [Fact]
    public void ASignatureLevelAloneSeedsTheFunction()
    {
        var levelled = Local("Levelled", Integer, CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));
        var free = Local("Free", Integer, CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));

        using var signatures = StructReceivers.Enter(LevelOf(levelled, ThisTier.ReadonlyRef));
        using var reach = LocalReceiverReach.Enter(Declaring(levelled, free), owner);

        Assert.True(LocalReceiverReach.Contains(levelled));
        Assert.False(LocalReceiverReach.Contains(free));
    }

    [Fact]
    public void ABodyThatReachesThisSeedsTheFunction()
    {
        var read = Local("Read", Integer, CloneFragments.Return(FieldOf(owner)));
        var free = Local("Free", Integer, CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(read, free), owner);

        Assert.True(LocalReceiverReach.Contains(read));
        Assert.False(LocalReceiverReach.Contains(free));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void OnlyAnUnqualifiedInstanceMemberReferenceSeedsTheFunction(bool qualified, bool isStatic, bool seeds)
    {
        var member = new Method("Tick", Integer, [], CloneFragments.Public with { IsStatic = isStatic }) { DeclaringType = owner };
        var receiver = qualified ? CloneFragments.Ref(new LocalVariable("other", owner)) : null;
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, member, new FunctionType([], Integer));
        var hold = Local("Hold", model.Type("Void"),
            new LocalDeclarationStatement(new LocalVariable("callback", reference.Type), reference));

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(hold), owner);

        Assert.Equal(seeds, LocalReceiverReach.Contains(hold));
    }

    [Fact]
    public void ReceiverUsePropagatesThroughEveryTransitiveLocalCaller()
    {
        var leaf = Local("Leaf", Integer, CloneFragments.Return(FieldOf(owner)));
        var middle = Local("Middle", Integer, CloneFragments.Return(Call(leaf)));
        var top = Local("Top", Integer, CloneFragments.Return(Call(middle)));
        var free = Local("Free", Integer, CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));
        var bystander = Local("Bystander", Integer, CloneFragments.Return(Call(free)));

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(top, bystander, middle, free, leaf), owner);

        Assert.True(LocalReceiverReach.Contains(leaf));
        Assert.True(LocalReceiverReach.Contains(middle));
        Assert.True(LocalReceiverReach.Contains(top));
        Assert.False(LocalReceiverReach.Contains(free));
        Assert.False(LocalReceiverReach.Contains(bystander));
    }

    [Fact]
    public void OnlyAReferenceToACarrierMakesTheReferencingFunctionACarrier()
    {
        var leaf = Local("Leaf", Integer, CloneFragments.Return(FieldOf(owner)));
        var free = Local("Free", Integer, CloneFragments.Return(HandBuiltModel.Literal(Integer, 6)));
        var hold = Holding(leaf);
        var holdFree = Holding(free);

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(hold, holdFree, leaf, free), owner);

        Assert.True(LocalReceiverReach.Contains(hold));
        Assert.False(LocalReceiverReach.Contains(holdFree));
        Assert.False(LocalReceiverReach.Contains(free));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANestedDeclarationReachesItsEnclosingFunctionOnlyThroughACall(bool called)
    {
        var inner = Local("Inner", Integer, CloneFragments.Return(FieldOf(owner)));
        var result = called ? Call(inner) : (Expression)HandBuiltModel.Literal(Integer, 6);
        var outer = Local("Outer", Integer, new LocalFunctionStatement(inner, []), CloneFragments.Return(result));

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(outer), owner);

        Assert.True(LocalReceiverReach.Contains(inner));
        Assert.Equal(called, LocalReceiverReach.Contains(outer));
    }

    [Fact]
    public void ContainsAnswersForASpecializationOfACarrier()
    {
        var leaf = Local("Leaf", Integer, CloneFragments.Return(FieldOf(owner)));
        var specialized = new Method("Leaf", Integer, [], default) { SourceDeclaration = leaf };
        var unrelated = new Method("Leaf", Integer, [], default);

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(leaf), owner);

        Assert.True(LocalReceiverReach.Contains(specialized));
        Assert.False(LocalReceiverReach.Contains(unrelated));
    }

    [Fact]
    public void ACallThroughASpecializationReachesItsCaller()
    {
        var leaf = Local("Leaf", Integer, CloneFragments.Return(FieldOf(owner)));
        var specialized = new Method("Leaf", Integer, [], default) { SourceDeclaration = leaf };
        var caller = Local("Caller", Integer, CloneFragments.Return(Call(specialized)));

        using var signatures = StructReceivers.Enter(Signatures.Empty);
        using var reach = LocalReceiverReach.Enter(Declaring(caller, leaf), owner);

        Assert.True(LocalReceiverReach.Contains(caller));
    }

    private IMistType Integer => model.Type("Int32");

    private FieldReferenceExpression FieldOf(MemberType declaring)
    {
        var field = new Field("N", Integer, OwnershipKind.Unrestricted, CloneFragments.Public) { DeclaringType = declaring };
        return new FieldReferenceExpression(HandBuiltModel.Node(), field);
    }

    private static Method Local(string name, IMistType result, params Statement[] statements)
    {
        return new Method(name, result, [], default) { Body = HandBuiltModel.Block(statements) };
    }

    private static Block Declaring(params Method[] functions)
    {
        return HandBuiltModel.Block([.. functions.Select(function => new LocalFunctionStatement(function, []))]);
    }

    private Method Holding(Method function)
    {
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(), null, function, new FunctionType([], Integer));
        return Local("Hold" + function.Name, model.Type("Void"),
            new LocalDeclarationStatement(new LocalVariable("callback", reference.Type), reference));
    }

    private static InvocationExpression Call(Method method)
    {
        return CloneFragments.Call(method, null, 0);
    }

    private static Signatures LevelOf(Method method, ThisTier level)
    {
        return new Signatures(new Dictionary<object, MemberSignature> { [method] = MemberSignature.Nothing with { Level = level } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
    }
}