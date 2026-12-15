using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ExpandingClosingTests
{
    private readonly StructType int32 = new("Int32", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true, IsOwned = true } };
    private readonly List<MistType> declared = [];

    [Theory]
    [InlineData(false, nameof(CloneKind.Derived))]
    [InlineData(true, nameof(CloneKind.Refused))]
    public void AnOwnedClassClosingItsOwnFieldOverAGrowingArgumentIsJudged(bool changeableSecond, string expected)
    {
        var chain = Chain(new MemberModifiers { IsOwned = true }, changeableSecond);

        Assert.Equal(expected, Clones().Judge(new ConstructedType(chain, [int32])).Kind.ToString());
    }

    [Theory]
    [InlineData(false, nameof(CloneKind.Unchangeable))]
    [InlineData(true, nameof(CloneKind.Refused))]
    public void AReadonlyClassClosingItsOwnFieldOverAGrowingArgumentIsJudged(bool changeableSecond, string expected)
    {
        var chain = Chain(new MemberModifiers { IsReadonly = true }, changeableSecond);

        Assert.Equal(expected, Clones().Judge(new ConstructedType(chain, [int32])).Kind.ToString());
    }

    [Fact]
    public void AnUnchangeableClassClosingItsOwnFieldOverAGrowingArgumentIsCopyable()
    {
        var chain = Chain(new MemberModifiers { IsReadonly = true, IsOwned = true }, changeableSecond: false);

        Assert.True(OwnedTypes.IsCopyable(new ConstructedType(chain, [int32]), Clones()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefinitionClosedTwiceSideBySideIsExpandedForEachClosingWhateverTheFieldOrder(bool changeableFirst)
    {
        var customer = Type(new ClassType("Customer", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), default);
        Hold(customer, "Name", int32);

        var token = SideBySide("Token", customer, changeableFirst);

        Assert.Equal(CloneKind.Unchangeable, Clones().Judge(token).Kind);
        Assert.True(OwnedTypes.IsCopyable(token, Clones()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefinitionClosedOverARestrictedArgumentItDoesNotHoldLeavesItsHolderCopyableWhateverTheFieldOrder(bool restrictedFirst)
    {
        var ticket = Type(new StructType("Ticket", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), default);
        ticket.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Affine };
        Hold(ticket, "N", int32);

        Assert.True(OwnedTypes.IsCopyable(SideBySide("Pass", ticket, restrictedFirst), Clones()));
    }

    private StructType SideBySide(string name, IMistType argument, bool argumentFirst)
    {
        var id = Type(new StructType("Id<>", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), new MemberModifiers { IsReadonly = true });
        _ = DeclarationFragments.Parameter(id, id.Scope, "T");
        Hold(id, "Value", int32);

        var holder = Type(new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), new MemberModifiers { IsOwned = true });
        IMistType plain = new ConstructedType(id, [int32]);
        IMistType closed = new ConstructedType(id, [argument]);
        Hold(holder, "A", argumentFirst ? closed : plain);
        Hold(holder, "B", argumentFirst ? plain : closed);
        return holder;
    }

    private CloneDerivation Clones()
    {
        return new CloneDerivation(declared);
    }

    // Chain<T> { Chain<Pair<T, S>> Next; T Value; }, where S is int or a changeable class.
    private ClassType Chain(MemberModifiers modifiers, bool changeableSecond)
    {
        var pair = Type(new StructType("Pair<,>", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), default);
        var first = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        var second = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        Hold(pair, "First", first);
        Hold(pair, "Second", second);

        IMistType held = int32;
        if(changeableSecond)
        {
            var style = Type(new ClassType("Style", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), default);
            Hold(style, "Size", int32);
            held = style;
        }

        var chain = Type(new ClassType("Chain<>", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()), modifiers);
        var parameter = DeclarationFragments.Parameter(chain, chain.Scope, "T");
        Hold(chain, "Next", new ConstructedType(chain, [new ConstructedType(pair, [parameter, held])]));
        Hold(chain, "Value", parameter);
        return chain;
    }

    private T Type<T>(T type, MemberModifiers modifiers) where T : ConcreteType
    {
        type.Modifiers = DeclarationFragments.Public with { IsOwned = modifiers.IsOwned, IsReadonly = modifiers.IsReadonly };
        declared.Add(type);
        return type;
    }

    private static void Hold(ConcreteType holder, string name, IMistType type)
    {
        holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
    }
}