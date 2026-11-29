using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v2 Requirement 8.13 for the <c>this</c> a derived <c>Clone()</c> needs: it calls each slot's own <c>Clone()</c> on the
/// receiver's fields, so it needs the largest tier any of those needs, through every way a field can hold the value and through
/// every level, and a lease that gives less refuses the call as it does the declared twin's.
/// </summary>
[Trait("Tier", "2")]
public sealed class DerivedCloneTierTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType counted = Class("Counted", new MemberModifiers { IsOwned = true });
    private readonly ClassType read = Class("Read", new MemberModifiers { IsOwned = true });
    private readonly ClassType car = Class("Car", new MemberModifiers { IsOwned = true });
    private readonly ClassType middle = Class("Middle", new MemberModifiers { IsOwned = true });
    private readonly ClassType parent = Class("Parent", new MemberModifiers { IsOwned = true });
    private readonly StructType copied = Struct("Copied");
    private readonly StructType inner = Struct("Inner");
    private readonly List<ClassType> derived = [];
    private readonly List<ClassType> missing = [];

    public DerivedCloneTierTests()
    {
        Declares(counted, ThisTier.Borrowed);
        Declares(read, ThisTier.Frozen);
        Derives(car);
        Derives(middle);
        Derives(parent);
    }

    [Theory]
    [InlineData("a field whose Clone changes it", ThisTier.Borrowed)]
    [InlineData("an optional field whose Clone changes it", ThisTier.Borrowed)]
    [InlineData("a tuple field holding one whose Clone changes it", ThisTier.Borrowed)]
    [InlineData("a union field holding one whose Clone changes it", ThisTier.Borrowed)]
    [InlineData("a field its base class holds", ThisTier.Borrowed)]
    [InlineData("a field a subclass holds", ThisTier.Borrowed)]
    [InlineData("a field a subclass of a subclass holds", ThisTier.Borrowed)]
    [InlineData("a field of a type parameter a type whose Clone changes it can close", ThisTier.Borrowed)]
    [InlineData("a field of a type parameter only types whose Clone reads can close", ThisTier.Frozen)]
    [InlineData("a field whose own Clone is derived from one that changes it", ThisTier.Borrowed)]
    [InlineData("a field whose Clone only reads it", ThisTier.Frozen)]
    [InlineData("a field that cannot change", ThisTier.None)]
    public void ADerivedCloneNeedsTheMostThisAnyCloneItCallsNeeds(string holding, ThisTier needed)
    {
        _ = holding switch
        {
            "a field whose Clone changes it" => Hold(car, "E", counted),
            "an optional field whose Clone changes it" => Hold(car, "E", new UnionType([counted, f.Void])),
            "a tuple field holding one whose Clone changes it" => Hold(car, "E", Tuple(counted, f.Int32)),
            "a union field holding one whose Clone changes it" => Hold(car, "E", new UnionType([counted, f.Int32])),
            "a field its base class holds" => Inherit(),
            "a field a subclass holds" => Subclass(car, "Sports", "E", counted),
            "a field a subclass of a subclass holds" => Subclass((ClassType)Subclass(car, "Sports", "N", f.Int32).DeclaringType!, "Grand", "E", counted),
            "a field of a type parameter a type whose Clone changes it can close" => Generic(),
            "a field of a type parameter only types whose Clone reads can close" => Generic(counted),
            "a field whose own Clone is derived from one that changes it" => Nest(),
            "a field whose Clone only reads it" => Hold(car, "E", read),
            _ => Hold(car, "E", f.Int32),
        };
        using var entered = Entered();

        Assert.Equal(needed, new ThisTiers().Required(car.DerivedClone!));
    }

    [Theory]
    [InlineData("a slot whose Clone changes it", ThisTier.Borrowed)]
    [InlineData("a slot whose Clone only reads it", ThisTier.Frozen)]
    [InlineData("a slot of a nested struct whose Clone changes it", ThisTier.Borrowed)]
    [InlineData("a tuple element whose Clone changes it", ThisTier.Borrowed)]
    [InlineData("no owned slot", ThisTier.None)]
    [InlineData("a slot of a type parameter", ThisTier.None)]
    public void TheCopyALendMakesNeedsTheMostAnySlotsCloneNeeds(string holding, ThisTier needed)
    {
        _ = holding switch
        {
            "a slot whose Clone changes it" => Hold(copied, "E", counted),
            "a slot whose Clone only reads it" => Hold(copied, "E", read),
            "a slot of a nested struct whose Clone changes it" => Hold(copied, "I", Nested()),
            "a tuple element whose Clone changes it" => Hold(copied, "E", Tuple(counted, f.Int32)),
            "a slot of a type parameter" => Hold(copied, "Item", Owned(copied)),
            _ => Hold(copied, "N", f.Int32),
        };
        using var entered = Entered();

        Assert.Equal(needed, new ThisTiers().CopyRequired(copied));
    }

    [Fact]
    public void ADerivedCloneOfATypeThatHoldsItselfIsJudgedOnce()
    {
        _ = Hold(car, "Next", new UnionType([car, f.Void]));
        _ = Hold(car, "E", counted);
        using var entered = Entered();

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Required(car.DerivedClone!));
    }

    private StructType Nested()
    {
        _ = Hold(inner, "E", counted);
        Derives(inner);
        return inner;
    }

    private static TypeParameter Owned(ConcreteType holder)
    {
        var held = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        held.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        return held;
    }

    private static StructType Struct(string name)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public with { IsOwned = true } };
    }

    private Field Inherit()
    {
        car.BaseType = parent;
        return Hold(parent, "E", counted);
    }

    private Field Subclass(ClassType below, string name, string field, IMistType held)
    {
        var sub = Class(name, new MemberModifiers { IsOwned = true });
        sub.BaseType = below;
        Derives(sub);
        derived.Add(sub);
        return Hold(sub, field, held);
    }

    private Field Generic(params ClassType[] absent)
    {
        missing.AddRange(absent);
        var held = DeclarationFragments.Parameter(car, car.Scope, "T");
        held.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        return Hold(car, "Item", held);
    }

    private Field Nest()
    {
        _ = Hold(middle, "E", counted);
        return Hold(car, "M", middle);
    }

    private static void Declares(ClassType type, ThisTier tier)
    {
        type.MethodsList.Add(new Method("Clone", type, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = type, DeclaredThisTier = tier });
    }

    private static void Derives(ConcreteType type)
    {
        type.DerivedClone = new Method("Clone", type, [], DeclarationFragments.Public with { IsOwned = true, IsReadonly = true }) { DeclaringType = type, IsDerivedClone = true };
    }

    private IDisposable Entered()
    {
        IReadOnlyList<MistType> types = [.. new MistType[] { counted, read, car, middle, parent, copied, inner }.Except(missing), .. derived, .. f.Types];
        f.Model.Model.Clones = new CloneDerivation(types);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(types.OfType<DeclaredType>());
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }
}