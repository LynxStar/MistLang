using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AliasTransparencyTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void AConstructionOverAnAbsorbingPackAliasBindsEveryArgumentIntoThePack(int count)
    {
        var arguments = new IMistType[] { built.Type("Int32"), built.Type("String"), built.Type("Boolean") }[..count];
        var action = Construct(Action(), arguments);

        var expanded = Assert.IsType<FunctionType>(AliasTransparency.Expand(action, built.Interner));

        Assert.Equal<IMistType>(arguments, expanded.ParameterTypes);
        Assert.Same(built.Type("Void"), expanded.ReturnType);
    }

    [Fact]
    public void AConstructionOverAnAliasNotYetResolvedIsLeftAsWritten()
    {
        var action = Action();
        action.AliasedType = null;
        var constructed = Construct(action, [built.Type("Int32")]);

        Assert.Same(constructed, AliasTransparency.Expand(constructed, built.Interner));
    }

    [Fact]
    public void AConstructionOverATypeThatIsNoAliasIsLeftAsWritten()
    {
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var constructed = Construct(box, [built.Type("Int32")]);

        Assert.Same(constructed, AliasTransparency.Expand(constructed, built.Interner));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AQualificationOverAnAliasIsKeptOnTheExpandedReferent(bool interned)
    {
        var integer = built.Type("Int32");
        var boxed = Construct(Box(out var box), [integer]);
        var written = QualifiedType.Create(boxed, OwnershipKind.ReadonlyRef);
        var interner = interned ? built.Interner : null;

        var expanded = Assert.IsType<QualifiedType>(AliasTransparency.Expand(written, interner));

        Assert.Equal(OwnershipKind.ReadonlyRef, expanded.Ownership);
        var referent = Assert.IsType<ConstructedType>(expanded.ReferentType);
        Assert.Same(box, referent.Definition);
        Assert.Same(integer, Assert.Single(referent.TypeArguments));
        Assert.Equal(interned, ReferenceEquals(expanded, built.Interner.GetOrCreateQualifiedType(Construct(box, [integer]), OwnershipKind.ReadonlyRef)));
    }

    [Fact]
    public void AQualificationWithNothingToExpandIsLeftAsWritten()
    {
        var written = QualifiedType.Create(built.Type("Int32"), OwnershipKind.ReadonlyRef);

        Assert.Same(written, AliasTransparency.Expand(written, built.Interner));
    }

    [Fact]
    public void AnAbsorbingPackIsBoundWithoutASuppliedInterner()
    {
        var action = Construct(Action(), [built.Type("Int32"), built.Type("String")]);

        var expanded = Assert.IsType<FunctionType>(AliasTransparency.Expand(action, interner: null));

        Assert.Equal<IMistType>([built.Type("Int32"), built.Type("String")], expanded.ParameterTypes);
    }

    [Fact]
    public void APackBehindAFixedSlotIsBoundInItsOwnDomain()
    {
        var action = Action();
        var result = new TypeParameter("TResult", 0, action.Scope, action);
        var pack = action.TypeParametersList[0];
        action.TypeParametersList.Insert(0, result);
        action.AliasedType = new FunctionType([new SpreadType(pack)], result);
        var constructed = Construct(action, [built.Type("Boolean"), built.Type("Int32"), built.Type("String")]);

        var expanded = Assert.IsType<FunctionType>(AliasTransparency.Expand(constructed, built.Interner));

        Assert.Equal<IMistType>([built.Type("Int32"), built.Type("String")], expanded.ParameterTypes);
        Assert.Same(built.Type("Boolean"), expanded.ReturnType);
    }

    [Fact]
    public void APackWithoutADomainIsSubstitutedFromTheArgumentsAsWritten()
    {
        var action = Action();
        action.TypeParametersList[0].Domain = null;
        action.AliasedType = new FunctionType([action.TypeParametersList[0]], built.Type("Void"));
        var constructed = Construct(action, [built.Type("Int32")]);

        var expanded = Assert.IsType<FunctionType>(AliasTransparency.Expand(constructed, built.Interner));

        Assert.Same(built.Type("Int32"), Assert.Single(expanded.ParameterTypes));
    }

    [Fact]
    public void AListTooShortForItsPackIsSubstitutedFromTheArgumentsAsWritten()
    {
        var action = Action();
        foreach(var name in new[] { "First", "Second" })
        {
            action.TypeParametersList.Insert(0, new TypeParameter(name, 0, action.Scope, action));
        }

        action.AliasedType = new FunctionType([action.TypeParametersList[0]], built.Type("Void"));
        var constructed = Construct(action, [built.Type("Int32")]);

        var expanded = Assert.IsType<FunctionType>(AliasTransparency.Expand(constructed, built.Interner));

        Assert.Same(built.Type("Int32"), Assert.Single(expanded.ParameterTypes));
    }

    private TypeAlias Box(out ClassType box)
    {
        box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var alias = new TypeAlias("Boxed<>", "Probe", null, null, new TypeAliasDeclarationNode());
        var parameter = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);
        alias.AliasedType = Construct(box, [parameter]);
        return alias;
    }

    private TypeAlias Action()
    {
        var domain = built.Interner.GetOrCreateConstructedType(
            built.Type("Array<,>"), [built.Type("Type"), built.Interner.GetOrCreateUnknownValue(built.Type("Int32"))]);
        var action = new TypeAlias("Action<>", "Standard", null, null, new TypeAliasDeclarationNode());
        var pack = new TypeParameter("TArgs", 0, action.Scope, action) { PackKind = TypePackKind.Unbracketed, Domain = domain };
        action.TypeParametersList.Add(pack);
        action.AliasedType = new FunctionType([new SpreadType(pack)], built.Type("Void"));
        return action;
    }

    private ConstructedType Construct(IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        return built.Interner.GetOrCreateConstructedType(definition, arguments);
    }
}