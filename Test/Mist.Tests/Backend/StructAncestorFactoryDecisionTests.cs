using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The factory's declaration and its two kinds of call site, the ancestor conversion and a stamp, are
/// written apart and only these decisions keep them matched: the name is free on the struct whichever
/// kind of member holds the plain one, since C# refuses a duplicate member; the transported state is
/// every instance field and then every property with storage of its own, the same selection and order whether read as
/// members or as types; and the call passes each declared parameter in place, then a marker of the
/// declared marker type.
/// </summary>
[Trait("Tier", "1")]
public sealed class StructAncestorFactoryDecisionTests
{
    private static readonly MemberModifiers Instance = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Shared = Instance with { IsStatic = true };
    private readonly HandBuiltModel built = new();
    private readonly StructType owner = HandBuiltModel.Struct("Owner");

    [Theory]
    [InlineData("method")]
    [InlineData("field")]
    [InlineData("property")]
    public void TheFactoryNameAvoidsAMemberOfAnyKindThatHoldsThePlainName(string kind)
    {
        var plain = StructAncestorFactory.Name(new FlattenedStruct([], [], []));
        var integer = built.Type("Int32");
        var flattened = kind switch
        {
            "method" => new FlattenedStruct([], [Method(plain)], []),
            "field" => new FlattenedStruct([Field(plain, integer, Instance)], [], []),
            _ => new FlattenedStruct([], [], [Auto(plain, integer, Instance)]),
        };

        Assert.NotEqual(plain, StructAncestorFactory.Name(flattened));
    }

    [Fact]
    public void TheFactoryNameAvoidsTheFirstFallbackWhenAMemberHoldsThatToo()
    {
        var plain = StructAncestorFactory.Name(new FlattenedStruct([], [], []));
        var fallback = StructAncestorFactory.Name(new FlattenedStruct([], [Method(plain)], []));
        var flattened = new FlattenedStruct([Field(fallback, built.Type("Int32"), Instance)], [Method(plain)], []);

        var name = StructAncestorFactory.Name(flattened);

        Assert.NotEqual(plain, name);
        Assert.NotEqual(fallback, name);
    }

    [Fact]
    public void OnlyInstanceFieldsThenInstanceAutoPropertiesAreTransported()
    {
        var integer = built.Type("Int32");
        var text = built.Type("String");
        var flag = built.Type("Boolean");
        var flattened = new FlattenedStruct(
            [Field("First", integer, Instance), Field("Count", integer, Shared), Field("Second", text, Instance)],
            [],
            [
                new Property("Computed", text, Instance) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } },
                Auto("Held", flag, Instance),
                Auto("Total", integer, Shared),
                new Property("Fixed", integer, Instance) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true, IsInit = true } },
            ]);

        Assert.Equal<FactoryMember>(
            [
                new("First", TypeNameEmitter.Emit(integer)),
                new("Second", TypeNameEmitter.Emit(text)),
                new("Held", TypeNameEmitter.Emit(flag)),
                new("Fixed", TypeNameEmitter.Emit(integer)),
            ],
            StructAncestorFactory.Members(flattened));
        Assert.Equal<IMistType>([integer, text, flag, integer], StructAncestorFactory.MemberTypes(flattened));
    }

    [Fact]
    public void APropertyWhoseAccessorsUseFieldIsTransportedThroughItsStorageRatherThanItsAccessors()
    {
        var integer = built.Type("Int32");
        var body = new PropertyAccessor { Body = HandBuiltModel.Block() };
        var bodied = new Property("Backed", integer, Instance) { Getter = body, Setter = body, UsesBackingField = true };
        var initialized = new Property("Once", integer, Instance)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(), IsInit = true },
            UsesBackingField = true,
        };
        var shared = new Property("Total", integer, Shared) { Getter = body, Setter = body, UsesBackingField = true };
        var flattened = new FlattenedStruct([], [], [bodied, initialized, shared]);

        var members = StructAncestorFactory.Members(flattened);

        Assert.Equal([BackingStorage.DeclaredField(bodied), BackingStorage.DeclaredField(initialized)], members.Select(member => member.Name));
        Assert.Equal([BackingStorage.DeclaredField(bodied), "Once"], members.Select(member => member.Carried));
        Assert.Equal<IMistType>([integer, integer], StructAncestorFactory.MemberTypes(flattened));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInheritedPropertyIsTransportedOnlyWhereItsDeclarationHasStorage(bool usesField)
    {
        var root = HandBuiltModel.Struct("Root");
        root.PropertiesList.Add(new Property("Value", built.Type("Int32"), Instance)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = usesField ? new PropertyAccessor { Body = HandBuiltModel.Block(), IsInit = true } : null,
            UsesBackingField = usesField,
        });
        owner.BaseType = root;

        var flattened = new StructFlattener(new DiagnosticBag()).Flatten(owner);

        Assert.Equal(usesField ? 1 : 0, StructAncestorFactory.Members(flattened).Length);
        Assert.Equal(usesField ? 1 : 0, StructAncestorFactory.MemberTypes(flattened).Length);
    }

    [Fact]
    public void AFieldIsTransportedAsTheStructCarriesItRatherThanAsDeclared()
    {
        var declared = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var carried = built.Type("Int32");
        var field = new FlattenedField(new Field("Value", declared, OwnershipKind.Unrestricted, Instance), carried, Accessibility.Public)
        {
            DeclaringStruct = owner,
        };
        var flattened = new FlattenedStruct([field], [], []);

        Assert.Equal(TypeNameEmitter.Emit(carried), Assert.Single(StructAncestorFactory.Members(flattened)).TypeName);
        Assert.Same(carried, Assert.Single(StructAncestorFactory.MemberTypes(flattened)));
    }

    [Fact]
    public void AnInheritedAutoPropertyIsTransportedAtTheTypeItsBaseClauseBinds()
    {
        var ancestor = HandBuiltModel.Struct("Held<>");
        var declared = DeclarationFragments.Parameter(ancestor, ancestor.Scope, "T");
        var carried = built.Type("Int32");
        var property = new Property("Value", declared, Instance) { DeclaringType = ancestor, Getter = new PropertyAccessor { IsAuto = true } };
        var flattened = new FlattenedStruct([], [], [property])
        {
            PropertyPaths = new Dictionary<Property, IReadOnlyList<ConstructedType>> { [property] = [new ConstructedType(ancestor, [carried])] },
        };

        Assert.Same(carried, Assert.Single(StructAncestorFactory.MemberTypes(flattened)));
        Assert.Equal(TypeNameEmitter.Emit(carried), Assert.Single(StructAncestorFactory.Members(flattened)).TypeName);
    }

    [Fact]
    public void TheCallPassesEveryDeclaredParameterInPlaceThenAMarkerOfTheDeclaredMarkerType()
    {
        ImmutableArray<FactoryMember> members = [new("A", "int"), new("B", "string"), new("C", "bool")];

        var parameters = StructAncestorFactory.Parameters(members).Split(", ").Select(parameter => parameter.Split(' ')).ToList();
        var arguments = StructAncestorFactory.Arguments(members).Split(", ");

        Assert.Equal(members.Select(member => member.TypeName), parameters.SkipLast(1).Select(parameter => parameter[0]));
        Assert.Equal(parameters.SkipLast(1).Select(parameter => parameter[1]), arguments.SkipLast(1));
        Assert.Equal($"default({parameters[^1][0]})", arguments[^1]);
    }

    private Method Method(string name)
    {
        return new Method(name, built.Type("Void"), [], Instance) { DeclaringType = owner };
    }

    private FlattenedField Field(string name, IMistType type, MemberModifiers modifiers)
    {
        return new FlattenedField(new Field(name, type, OwnershipKind.Unrestricted, modifiers), type, Accessibility.Public)
        {
            DeclaringStruct = owner,
        };
    }

    private Property Auto(string name, IMistType type, MemberModifiers modifiers)
    {
        return new Property(name, type, modifiers) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
    }
}