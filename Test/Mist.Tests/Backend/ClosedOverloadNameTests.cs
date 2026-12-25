using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Members of a generic type that Mist tells apart by a type parameter and that C# cannot once the parameter is closed
/// (method-overloading 3.8), where the backend writes the type closed: a copy for each closing, or a derived struct that
/// declares its base's members again.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClosedOverloadNameTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void OverloadsThatCoincideAtOneCopy_AreNamedApartAtEveryClosing()
    {
        var holder = Generic(HandBuiltModel.Class("V<>"));
        var fixedAt = Declare(holder, "Add", model.Type("Int32"));
        var open = Declare(holder, "Add", holder.TypeParametersList[0]);
        var other = Declare(holder, "Sum", holder.TypeParametersList[0]);

        using var names = OverloadNames.Enter([], [holder], copies: Copies(holder, "Int32", "String"));

        Assert.Equal("Add\u01C0int", OverloadNames.Of(fixedAt));
        Assert.Equal("Add\u01C0T", OverloadNames.Of(open));
        Assert.Null(OverloadNames.Of(other));
    }

    [Fact]
    public void OverloadsNoCopyBringsTogether_KeepTheirNames()
    {
        var holder = Generic(HandBuiltModel.Class("V<>"));
        var fixedAt = Declare(holder, "Add", model.Type("Int32"));
        var open = Declare(holder, "Add", holder.TypeParametersList[0]);

        using var names = OverloadNames.Enter([], [holder], copies: Copies(holder, "String"));

        Assert.Null(OverloadNames.Of(fixedAt));
        Assert.Null(OverloadNames.Of(open));
    }

    [Fact]
    public void TheOneOverloadThatFillsASlot_KeepsTheNameTheSlotAsksFor()
    {
        var contract = new AbstractType("IAdd", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        _ = Declare(contract, "Add", model.Type("Int32"));
        var holder = Generic(HandBuiltModel.Class("V<>"));
        holder.BaseAbstractTypes.Add(contract);
        var fixedAt = Declare(holder, "Add", model.Type("Int32"));
        var open = Declare(holder, "Add", holder.TypeParametersList[0]);

        using var names = OverloadNames.Enter([], [holder], copies: Copies(holder, "Int32"));

        Assert.Null(OverloadNames.Of(fixedAt));
        Assert.Equal("Add\u01C0T", OverloadNames.Of(open));
    }

    [Fact]
    public void OverloadsThatEachFillASlot_AreAllNamedApartLikeTheSlotsTheyFill()
    {
        var contract = Generic(new AbstractType("IAdd<>", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public });
        var fixedSlot = Declare(contract, "Add", model.Type("Int32"));
        var openSlot = Declare(contract, "Add", contract.TypeParametersList[0]);
        var holder = Generic(HandBuiltModel.Class("V<>"));
        holder.BaseAbstractTypes.Add(model.Interner.GetOrCreateConstructedType(contract, [holder.TypeParametersList[0]]));
        var fixedAt = Declare(holder, "Add", model.Type("Int32"));
        var open = Declare(holder, "Add", holder.TypeParametersList[0]);

        using var names = OverloadNames.Enter([], [contract, holder],
            copies: type => ReferenceEquals(type, contract) ? [Closed(contract, "Int32")] : ReferenceEquals(type, holder) ? [Closed(holder, "Int32")] : []);

        Assert.Equal("Add\u01C0int", OverloadNames.Of(fixedSlot));
        Assert.Equal("Add\u01C0T", OverloadNames.Of(openSlot));
        Assert.Equal(OverloadNames.Of(fixedSlot), OverloadNames.Of(fixedAt));
        Assert.Equal(OverloadNames.Of(openSlot), OverloadNames.Of(open));
    }

    [Fact]
    public void OverloadsOfATypeNestedInACopiedOne_AreNamedApartWhereTheOuterClosingBringsThemTogether()
    {
        var outer = Generic(HandBuiltModel.Class("V<>"));
        var inner = new ClassType("Inner", "Probe", new Scope(null), outer, null);
        var fixedAt = Declare(inner, "Add", model.Type("Int32"));
        var open = Declare(inner, "Add", outer.TypeParametersList[0]);

        using var names = OverloadNames.Enter([], [outer, inner], copies: Copies(outer, "Int32"));

        Assert.Equal("Add\u01C0int", OverloadNames.Of(fixedAt));
        Assert.Equal("Add\u01C0T", OverloadNames.Of(open));
    }

    [Fact]
    public void AParameterANestedTypeDeclares_StaysOpenWhereTheOuterClosingIsWritten()
    {
        var outer = Generic(HandBuiltModel.Class("V<>"));
        var inner = new ClassType("Inner", "Probe", new Scope(null), outer, null);
        var own = new TypeParameter("U", 0, inner.Scope, inner);
        inner.TypeParametersList.Add(own);
        var byOwn = Declare(inner, "Add", own);
        var open = Declare(inner, "Add", outer.TypeParametersList[0]);

        using var names = OverloadNames.Enter([], [outer, inner], copies: Copies(outer, "Int32"));

        Assert.Null(OverloadNames.Of(byOwn));
        Assert.Null(OverloadNames.Of(open));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    public void OverloadsThatCoincideAtOneCopy_AreNamedApartWhereBothAreTakenByReference(bool fixedByReference, bool isReadonly, bool apart)
    {
        var holder = Generic(HandBuiltModel.Class("V<>"));
        var fixedAt = Declare(holder, "Add", model.Type("Int32"), new ParameterModifier(isReadonly, fixedByReference, OwnershipKind.Unrestricted));
        var open = Declare(holder, "Add", holder.TypeParametersList[0], new ParameterModifier(false, true, OwnershipKind.Unrestricted));

        using var names = OverloadNames.Enter([], [holder], copies: Copies(holder, "Int32"));

        Assert.Equal(apart ? "Add\u01C0int" : null, OverloadNames.Of(fixedAt));
        Assert.Equal(apart ? "Add\u01C0T" : null, OverloadNames.Of(open));
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void ConstructorsAndIndexersThatCoincideAtOneCopy_TakeAMarkerEach(string closing, bool marked)
    {
        var holder = Generic(HandBuiltModel.Class("V<>"));
        var integer = model.Type("Int32");
        Constructor[] constructors =
        [
            new Constructor("V<>", holder, [new Parameter("value", integer)], DeclarationFragments.Public) { DeclaringType = holder, DeclarationNode = HandBuiltModel.Node(1) },
            new Constructor("V<>", holder, [new Parameter("value", holder.TypeParametersList[0])], DeclarationFragments.Public) { DeclaringType = holder, DeclarationNode = HandBuiltModel.Node(2) },
        ];
        Indexer[] indexers =
        [
            new Indexer(integer, [new Parameter("at", integer)], DeclarationFragments.Public) { DeclaringType = holder, DeclarationNode = HandBuiltModel.Node(3) },
            new Indexer(integer, [new Parameter("at", holder.TypeParametersList[0])], DeclarationFragments.Public) { DeclaringType = holder, DeclarationNode = HandBuiltModel.Node(4) },
        ];
        holder.ConstructorsList.AddRange(constructors);
        holder.IndexersList.AddRange(indexers);

        using var names = OverloadNames.Enter([], [holder], copies: Copies(holder, closing));

        object[] members = [.. constructors, .. indexers];
        Assert.All(members, member => Assert.Equal(marked, OverloadNames.Marker(member) is not null));
        Assert.Equal(marked ? 4 : 1, members.Select(OverloadNames.Marker).Distinct().Count());
    }

    [Fact]
    public void OverloadsOfOneBaseThatCoincideWhereADerivedStructClosesIt_AreNamedApart()
    {
        var root = Generic(HandBuiltModel.Struct("V<>"));
        var fixedAt = Declare(root, "Add", model.Type("Int32"));
        var open = Declare(root, "Add", root.TypeParametersList[0]);
        var apart = HandBuiltModel.Struct("Words");
        apart.BaseType = Closed(root, "String");

        using(OverloadNames.Enter([], [root, apart]))
        {
            Assert.Null(OverloadNames.Of(fixedAt));
            Assert.Null(OverloadNames.Of(open));
        }

        var together = HandBuiltModel.Struct("Numbers");
        together.BaseType = Closed(root, "Int32");

        using var names = OverloadNames.Enter([], [root, apart, together]);

        Assert.Equal("Add\u01C0int", OverloadNames.Of(fixedAt));
        Assert.Equal("Add\u01C0T", OverloadNames.Of(open));
    }

    private Func<MemberType, IEnumerable<ConstructedType>> Copies(MemberType copied, params string[] closings)
    {
        return type => ReferenceEquals(type, copied) ? [.. closings.Select(closing => Closed(copied, closing))] : [];
    }

    private ConstructedType Closed(MemberType definition, string argument)
    {
        return model.Interner.GetOrCreateConstructedType(definition, [model.Type(argument)]);
    }

    private static T Generic<T>(T definition)
        where T : MemberType
    {
        definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        return definition;
    }

    private Method Declare(MemberType owner, string name, IMistType parameter, ParameterModifier modifier = default)
    {
        var method = new Method(name, model.Type("String"), [new Parameter("value", parameter, modifier)], DeclarationFragments.Public) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }
}