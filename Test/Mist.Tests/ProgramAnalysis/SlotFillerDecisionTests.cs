using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed class SlotFillerDecisionTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AnInstanceAbstractMethodWithoutADefaultIsASlot(bool hasBody, bool isStatic, bool isSlot)
    {
        var slot = new Method("Read", f.Int32, [], DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = f.Reader,
            Body = hasBody ? HandBuiltModel.Block() : null,
        };
        var closed = new Method("Read", f.Int32, [], DeclarationFragments.Public) { SourceDeclaration = slot };

        Assert.Equal(isSlot, SlotFillers.IsSlot(closed));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnOwnedSlotCanBeAnsweredOnlyByATypeThatSatisfiesItsDiscipline()
    {
        var clones = new CloneDerivation([f.Engine, f.Token]);

        Assert.False(SlotFillers.CanBe(f.LinearConstrained, f.Engine, clones));
        Assert.True(SlotFillers.CanBe(f.LinearConstrained, f.Token, clones));
        Assert.True(SlotFillers.CanBe(f.Constrained, f.Engine, clones));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ATransitiveSubclassMustReachTheReceiversClosedBase(bool sameArgument)
    {
        var parent = Declared("Parent<>", new MemberModifiers { IsOwned = true });
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        var middle = Declared("Middle<>", default);
        var argument = DeclarationFragments.Parameter(middle, middle.Scope, "U");
        middle.BaseType = new ConstructedType(parent, [argument]);
        var child = Declared("Child", default);
        child.BaseType = new ConstructedType(middle, [sameArgument ? f.Int32 : HandBuiltModel.Struct("Boolean")]);

        Assert.Equal(sameArgument, ReceiverReachability.CanBe(child, new ConstructedType(parent, [f.Int32])));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void RepeatedArgumentsKeepTheCandidateEvenWhenTheyDisagree()
    {
        var parent = Declared("Parent<,>", new MemberModifiers { IsOwned = true });
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "U");
        var child = Declared("Child<>", default);
        var shared = DeclarationFragments.Parameter(child, child.Scope, "T");
        child.BaseType = new ConstructedType(parent, [shared, shared]);

        Assert.True(ReceiverReachability.CanBe(child, new ConstructedType(parent, [f.Int32, HandBuiltModel.Struct("Boolean")])));
        Assert.True(ReceiverReachability.CanBe(child, new ConstructedType(parent, [f.Int32, f.Int32])));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnOpenShapeOrConstraintKeepsTheGenericFillerEligible(bool constrained, bool compatible)
    {
        var (child, receiver, types) = f.GenericReceiver(constrained, compatible);

        Assert.True(SlotFillers.CanBe(receiver, child, new CloneDerivation(types)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(null)]
    [InlineData(1L)]
    [InlineData(2L)]
    public void ArrayLengthsKeepTheGenericFillerEligible(long? length)
    {
        var argument = length is { } size ? (MistType)new LiftedType(f.Int32, size) : new UnknownValueType(f.Int32);
        var (child, receiver, types) = f.ArrayReceiver(argument, f.Model.Type("String"));

        Assert.True(SlotFillers.CanBe(receiver, child, new CloneDerivation(types)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnErasedLengthKeepsTheFillerWithARepeatedArgumentEligible(bool dependent, bool erasedFirst)
    {
        var parent = Declared("Parent<,>", new MemberModifiers { IsOwned = true });
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "V");
        var child = Declared("Child<>", default);
        var shared = DeclarationFragments.Parameter(child, child.Scope, "U");
        if(dependent)
        {
            shared.IsDependent = true;
            shared.Domain = f.Int32;
        }

        var interner = f.Model.Interner;
        var array = f.Model.Type("Array<,>");
        var size = new LiftedType(f.Int32, 1L);
        var exact = interner.GetOrCreateConstructedType(array, [f.Int32, size]);
        var written = dependent ? (MistType)interner.GetOrCreateConstructedType(array, [f.Int32, shared]) : shared;
        child.BaseType = interner.GetOrCreateConstructedType(parent, [written, written]);
        var receiver = interner.GetOrCreateConstructedType(parent, erasedFirst ? [f.Array, exact] : [exact, f.Array]);

        Assert.True(SlotFillers.CanBe(receiver, child, new CloneDerivation([parent, child])));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnErasedLengthInAnEnclosingTypeKeepsTheFillerEligible(bool erasedFirst)
    {
        var parent = Declared("Parent<,>", new MemberModifiers { IsOwned = true });
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "V");
        var child = Declared("Child<>", default);
        var shared = DeclarationFragments.Parameter(child, child.Scope, "U");
        var outer = Declared("Outer<>", default);
        _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var inner = new ClassType("Inner", "Probe", new Scope(outer.Scope), outer, null);
        var interner = f.Model.Interner;
        var array = interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [f.Int32, new LiftedType(f.Int32, 1L)]);
        var exact = interner.GetOrCreateConstructedType(inner, [], interner.GetOrCreateConstructedType(outer, [array]));
        var erased = interner.GetOrCreateConstructedType(inner, [], interner.GetOrCreateConstructedType(outer, [f.Array]));
        child.BaseType = interner.GetOrCreateConstructedType(parent, [shared, shared]);
        var receiver = interner.GetOrCreateConstructedType(parent, erasedFirst ? [erased, exact] : [exact, erased]);

        Assert.True(SlotFillers.CanBe(receiver, child, new CloneDerivation([parent, child])));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("int")]
    [InlineData("bool | int")]
    [InlineData("int | string")]
    [InlineData("string")]
    public void AUnionBaseArgumentKeepsTheFillerEligible(string argument)
    {
        var (child, receiver, types) = f.UnionReceiver(argument);

        Assert.True(SlotFillers.CanBe(receiver, child, new CloneDerivation(types)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionBaseArgumentWithARepeatedParameterKeepsTheFillerEligible(bool coversAllConstituents)
    {
        var parent = Declared("Parent<,>", new MemberModifiers { IsOwned = true });
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "V");
        var child = Declared("Child<>", default);
        var parameter = DeclarationFragments.Parameter(child, child.Scope, "U");
        var interner = f.Model.Interner;
        var text = f.Model.Type("String");
        var boolean = HandBuiltModel.Struct("Boolean");
        var union = interner.GetOrCreateUnionType([parameter, text]);
        child.BaseType = interner.GetOrCreateConstructedType(parent, [union, parameter]);

        var targetUnion = interner.GetOrCreateUnionType([boolean, f.Int32, text]);
        var other = coversAllConstituents ? interner.GetOrCreateUnionType([boolean, f.Int32]) : boolean;
        var receiver = interner.GetOrCreateConstructedType(parent, [targetUnion, other]);

        Assert.True(SlotFillers.CanBe(receiver, child, new CloneDerivation([parent, child])));
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReportsFillersThatOwnedReceiversCanReach(bool owned)
    {
        var slot = new Method("Read", f.Int32, [], DeclarationFragments.Public) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);
        var holder = Declared("Reader", new MemberModifiers { IsOwned = owned });
        holder.BaseAbstractTypes.Add(f.Reader);
        var filler = new Method("Read", f.Int32, [], DeclarationFragments.Public) { DeclaringType = holder };
        holder.MethodsList.Add(filler);

        var fillers = new SlotFillers(new CloneDerivation([holder])).Of(slot);

        if(owned)
        {
            var answer = Assert.Single(fillers);
            Assert.Same(filler, answer.Filler);
            Assert.Same(holder, answer.Type);
        }
        else
        {
            Assert.Empty(fillers);
        }
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedMethodFillsTheSlotForEachReceiverThatConforms(bool redeclares)
    {
        var slot = new Method("Read", f.Int32, [], DeclarationFragments.Public) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);
        var parent = Declared("Parent", new MemberModifiers { IsOwned = true });
        parent.BaseAbstractTypes.Add(f.Reader);
        var inherited = new Method("Read", f.Int32, [], DeclarationFragments.Public) { DeclaringType = parent };
        parent.MethodsList.Add(inherited);
        var child = Declared("Child", new MemberModifiers());
        child.BaseType = parent;
        if(redeclares)
        {
            child.BaseAbstractTypes.Add(f.Reader);
        }

        var clones = new CloneDerivation([parent, child]);

        var answer = Assert.Single(new SlotFillers(clones).Of(slot), answer => SlotFillers.CanBe(child, answer.Type, clones));

        Assert.Same(child, answer.Type);
        Assert.Same(inherited, answer.Filler);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData(false)]
    [InlineData(true)]
    public void InheritedConformanceClosesItsSlotAndFillerWithTheBaseArguments(bool mapped)
    {
        var result = DeclarationFragments.Parameter(f.Reader, f.Reader.Scope, "Result");
        var slot = new Method("Read", result, [], DeclarationFragments.Public) { DeclaringType = f.Reader };
        f.Reader.MethodsList.Add(slot);

        var parent = Declared("Parent<>", new MemberModifiers { IsOwned = true });
        var parameter = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        var reader = f.Model.Interner.GetOrCreateConstructedType(f.Reader, [parameter]);
        var inherited = new Method(mapped ? "ReadItem" : "Read", parameter, [],
            DeclarationFragments.Public with { Accessibility = mapped ? Accessibility.Private : Accessibility.Public })
        { DeclaringType = parent };
        parent.MethodsList.Add(inherited);

        if(mapped)
        {
            parent.ConformancesList.Add(new ConformanceDeclaration(parent, reader, "Probe", [new MethodMapping(inherited, slot, reader)], [], HandBuiltModel.Node()));
        }
        else
        {
            parent.BaseAbstractTypes.Add(reader);
        }

        var child = Declared("Child", new MemberModifiers());
        child.BaseType = f.Model.Interner.GetOrCreateConstructedType(parent, [f.Int32]);
        child.MethodsList.Add(new Method("Read", mapped ? f.Int32 : f.Void, [], DeclarationFragments.Public) { DeclaringType = child });
        var clones = new CloneDerivation([parent, child]);

        var answer = Assert.Single(new SlotFillers(clones).Of(slot), answer => ReferenceEquals(answer.Type, child));

        Assert.Same(inherited, answer.Filler);
    }
}