using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class NewtypeConversionRuleTests
{
    private readonly HandBuiltModel built = new();
    private readonly List<IMistType> interned = [];

    [Theory]
    [InlineData(false, false, Accessibility.Private, Accessibility.Private, true)]
    [InlineData(true, false, Accessibility.Public, Accessibility.Internal, true)]
    [InlineData(true, false, Accessibility.Private, Accessibility.Public, false)]
    [InlineData(true, false, Accessibility.Public, Accessibility.Protected, false)]
    [InlineData(false, true, Accessibility.Private, Accessibility.Public, false)]
    public void ACloneInsideAGenericNeedsEveryEncloserOfItsSourceNameable(
        bool outerGeneric, bool innerGeneric, Accessibility sourceOwner, Accessibility sourceAccess, bool converts)
    {
        var outer = Nested("Outer", null, Accessibility.Public, outerGeneric);
        var inner = Nested("Inner", outer, Accessibility.Public, innerGeneric);
        var clone = Nested("Clone", inner, Accessibility.Public, generic: true);
        var source = Nested("Source", Nested("Owner", null, sourceOwner, generic: false), sourceAccess, generic: false);
        source.Modifiers = source.Modifiers with { IsReadonly = true };

        Assert.Equal(converts ? NewtypeConversionKind.Copied : NewtypeConversionKind.None, Plan(clone, source).Kind);
    }

    [Theory]
    [InlineData(true, false, false, nameof(NewtypeConversionKind.None))]
    [InlineData(false, true, false, nameof(NewtypeConversionKind.None))]
    [InlineData(true, true, true, nameof(NewtypeConversionKind.Wrapped))]
    public void APackOnEitherSideConvertsOnlyAnIntrinsicSource(bool cloneHasPack, bool sourceHasPack, bool intrinsic, string expected)
    {
        var clone = HandBuiltModel.Struct("Clone");
        var source = HandBuiltModel.Struct("Source");
        source.Modifiers = DeclarationFragments.Public with { IsIntrinsic = intrinsic };
        foreach(var (type, hasPack) in new[] { (clone, cloneHasPack), (source, sourceHasPack) })
        {
            _ = DeclarationFragments.Parameter(type, type.Scope, "T");
            if(hasPack)
            {
                DeclarationFragments.Parameter(type, type.Scope, "Rest").PackKind = TypePackKind.Unbracketed;
            }
        }

        Assert.Equal(expected, Plan(clone, source).Kind.ToString());
    }

    [Theory]
    [InlineData("", nameof(NewtypeConversionKind.Cloned))]
    [InlineData("unheld", nameof(NewtypeConversionKind.Cloned))]
    [InlineData("other argument", nameof(NewtypeConversionKind.None))]
    [InlineData("other abstract", nameof(NewtypeConversionKind.None))]
    [InlineData("no body", nameof(NewtypeConversionKind.None))]
    [InlineData("static", nameof(NewtypeConversionKind.None))]
    [InlineData("parameter", nameof(NewtypeConversionKind.None))]
    [InlineData("name", nameof(NewtypeConversionKind.None))]
    [InlineData("no twin", nameof(NewtypeConversionKind.None))]
    [InlineData("unheld no twin", nameof(NewtypeConversionKind.Unheld))]
    public void ASourceConvertsThroughItsOwnCloneWhenItsTwinIsFound(string change, string expected)
    {
        var source = Nested("Source", null, Accessibility.Public, generic: true);
        var clone = Nested("Clone", null, Accessibility.Public, generic: true);
        var sourceSelf = built.Interner.GetOrCreateConstructedType(source, source.TypeParametersList);
        var clonable = new AbstractType(change == "other abstract" ? "ICopyable<>" : "IClonable<>", "Standard", new Scope(null), null, null);
        source.BaseAbstractTypes.Add(new ConstructedType(clonable, [change == "other argument" ? clone : sourceSelf]));
        if(change.StartsWith("unheld", StringComparison.Ordinal))
        {
            source.Modifiers = source.Modifiers with { IsReadonly = true };
            source.FieldsList.Add(Field("next", source));
            clone.FieldsList.Add(Field("next", clone));
        }

        var node = new MethodDeclarationNode();
        source.MethodsList.Add(Clone(source, node, change));
        clone.MethodsList.Add(Clone(clone, new MethodDeclarationNode(), ""));
        clone.MethodsList.Add(Clone(clone, change.EndsWith("no twin", StringComparison.Ordinal) ? new MethodDeclarationNode() : node, ""));

        var plan = Plan(clone, sourceSelf);

        Assert.Equal(expected, plan.Kind.ToString());
        Assert.Equal([clone, source], interned);
        if(plan.Kind == NewtypeConversionKind.Cloned)
        {
            Assert.Same(source, plan.Source);
            Assert.Same(built.Interner.GetOrCreateConstructedType(clone, clone.TypeParametersList), plan.Itself);
            Assert.Same(source.MethodsList[0], plan.SourceClone);
            Assert.Same(clone.MethodsList[1], plan.RenamedClone);
        }
    }

    [Theory]
    [InlineData("field property base", "second")]
    [InlineData("property base", "Seen")]
    [InlineData("base", "Parent")]
    [InlineData("static", null)]
    public void TheFirstSlotThatNamesTheSourceIsTheRefusal(string differs, string? expected)
    {
        var clone = HandBuiltModel.Class("Clone", HandBuiltModel.Class(differs.Contains("base", StringComparison.Ordinal) ? "Renamed" : "Parent"));
        var source = HandBuiltModel.Class("Source", HandBuiltModel.Class("Parent"));
        source.Modifiers = DeclarationFragments.Public with { IsReadonly = true };
        foreach(var type in new[] { clone, source })
        {
            var modifiers = DeclarationFragments.Public;
            type.FieldsList.Add(new Field("shared", type, OwnershipKind.Unrestricted, modifiers with { IsStatic = true }));
            type.FieldsList.Add(Field("first", built.Type("Int32")));
            type.FieldsList.Add(Field("second", differs.Contains("field", StringComparison.Ordinal) ? type : source));
            type.PropertiesList.Add(new Property("Shared", type, modifiers with { IsStatic = true }));
            type.PropertiesList.Add(new Property("Seen", differs.Contains("property", StringComparison.Ordinal) ? type : source, modifiers));
        }

        var plan = Plan(clone, source);

        Assert.Equal(expected is null ? NewtypeConversionKind.Copied : NewtypeConversionKind.Unheld, plan.Kind);
        Assert.Equal(expected, plan.Unheld?.Member);
        if(expected == "second")
        {
            Assert.Same(clone, plan.Unheld!.Renamed);
            Assert.Same(source, plan.Unheld.Declared);
        }
    }

    [Theory]
    [InlineData("", nameof(NewtypeConversionKind.Derived))]
    [InlineData("converted", nameof(NewtypeConversionKind.None))]
    [InlineData("enclosed", nameof(NewtypeConversionKind.None))]
    [InlineData("underived", nameof(NewtypeConversionKind.None))]
    [InlineData("copyable", nameof(NewtypeConversionKind.None))]
    [InlineData("pack", nameof(NewtypeConversionKind.None))]
    [InlineData("unheld", nameof(NewtypeConversionKind.None))]
    public void ADerivedCopyIsPlannedOnlyWhenNothingRefusesIt(string change, string expected)
    {
        var source = HandBuiltModel.Class("Source");
        source.Modifiers = DeclarationFragments.Public with { IsReadonly = change == "copyable" };
        var clone = HandBuiltModel.Class("Clone");
        _ = HandBuiltModel.Conversion(clone, clone, built.Type("Int32"));
        if(change != "underived")
        {
            source.DerivedClone = new Method("Clone", source, [], DeclarationFragments.Public) { IsDerivedClone = true };
        }

        if(change == "converted")
        {
            clone.CastOperatorsList.Add(NewtypeConversions.Copy(clone, source, clone, isImplicit: false));
        }

        if(change == "pack")
        {
            DeclarationFragments.Parameter(clone, clone.Scope, "Rest").PackKind = TypePackKind.Unbracketed;
        }

        if(change == "unheld")
        {
            source.FieldsList.Add(Field("next", source));
            clone.FieldsList.Add(Field("next", clone));
        }

        var sourceType = change == "enclosed"
            ? new ConstructedType(source, [], new ConstructedType(HandBuiltModel.Class("Outer<>"), [built.Type("Int32")]))
            : (IMistType)source;

        var plan = NewtypeConversionRules.PlanDerived(clone, sourceType, Entities(sourceType));

        Assert.Equal(expected, plan.Kind.ToString());
        Assert.Equal(plan.Kind == NewtypeConversionKind.Derived ? [clone] : [], interned);
    }

    private NewtypeConversionPlan Plan(ConcreteType clone, IMistType sourceType)
    {
        return NewtypeConversionRules.Plan(clone, sourceType, Entities(sourceType));
    }

    private RecordedEntities Entities(IMistType sourceType)
    {
        return new RecordedEntities(new NewtypeEntities(sourceType, built.Interner), interned);
    }

    private static ClassType Nested(string name, MistType? owner, Accessibility access, bool generic)
    {
        var type = new ClassType(generic ? $"{name}<>" : name, "Probe", new Scope(null), owner, null)
        {
            Modifiers = new MemberModifiers { Accessibility = access },
        };
        if(generic)
        {
            _ = DeclarationFragments.Parameter(type, type.Scope, "T");
        }

        return type;
    }

    private static Field Field(string name, IMistType type)
    {
        return new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public);
    }

    private static Method Clone(ConcreteType owner, MethodDeclarationNode node, string change)
    {
        return new Method(
            change == "name" ? "Copy" : "Clone", owner, change == "parameter" ? [new Parameter("depth", owner)] : [],
            DeclarationFragments.Public with { IsStatic = change == "static" })
        {
            DeclarationNode = node,
            Body = change == "no body" ? null : HandBuiltModel.Block(),
        };
    }

    private sealed class RecordedEntities(INewtypeEntities entities, List<IMistType> interned) : INewtypeEntities
    {
        public bool IsPack(ITypeParameter parameter)
        {
            return entities.IsPack(parameter);
        }

        public bool HasBody(IMethod method)
        {
            return entities.HasBody(method);
        }

        public bool SharesDeclaration(IMethod first, IMethod second)
        {
            return entities.SharesDeclaration(first, second);
        }

        public bool HasDerivedClone(IConcreteType declared)
        {
            return entities.HasDerivedClone(declared);
        }

        public bool IsCloneConversion(ICastOperator conversion)
        {
            return entities.IsCloneConversion(conversion);
        }

        public IMistType SelfType(IConcreteType declared)
        {
            interned.Add(declared);
            return entities.SelfType(declared);
        }

        public IMistType Close(IMistType declared)
        {
            return entities.Close(declared);
        }
    }
}