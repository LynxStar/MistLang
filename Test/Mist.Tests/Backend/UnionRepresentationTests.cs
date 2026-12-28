using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnionRepresentationTests
{
    private static readonly UnionRepresentation Representation = UnionRepresentation.Instance;
    private readonly AbstractType poke = new("IPoke", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
    private readonly ClassType motor = OwnedSlotFragments.Class("Motor", new MemberModifiers { IsOwned = true });
    private readonly ClassType top = new("Object", "System", new Scope(null), null, null);
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null);
    private readonly ClassType text = new("String", "Standard", new Scope(null), null, null);

    public UnionRepresentationTests()
    {
        motor.BaseAbstractTypes.Add(poke);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContravarianceCanReachAClosedInterfaceThroughABase(bool varies)
    {
        var compared = new AbstractType("IComparable", "System", new Scope(null), null, null);
        compared.TypeParametersList.Add(new TypeParameter("T", 0, compared.Scope, compared) { ClrDeclaresIn = varies });
        motor.BaseAbstractTypes.Add(new ConstructedType(compared, [top]));
        var slot = new ConstructedType(compared, [text]);

        Assert.Equal(varies, Representation.Check(motor, slot).IsProven);
    }

    [Fact]
    public void ErasedTupleSlotsShareASpelling()
    {
        var plain = OwnedSlotFragments.Tuple(poke, integer);
        var refined = OwnedSlotFragments.Tuple(poke, HandBuiltModel.Refined(integer, "Small"));

        Assert.True(Representation.Spelt(plain, refined));
        Assert.True(Representation.Spelt(UnknownType.Instance, top));
        Assert.False(Representation.Spelt(plain, OwnedSlotFragments.Tuple(top, integer)));
    }

    [Fact]
    public void AListedBaseSurvivesTupleWideningAndRefinementErasure()
    {
        var source = OwnedSlotFragments.Tuple(motor, integer);
        var target = OwnedSlotFragments.Tuple(poke, HandBuiltModel.Refined(integer, "Small"));

        Assert.True(Representation.Check(source, target).IsProven);
        Assert.True(Representation.Check(source, OwnedSlotFragments.Tuple(UnknownType.Instance, integer)).IsProven);
    }

    [Theory]
    [InlineData("fits", true, true)]
    [InlineData("too large", false, false)]
    [InlineData("negated local", false, false)]
    [InlineData("unsettled sum", true, false)]
    public void WrittenTupleEvidenceDistinguishesNonconstantsFromUnsettledFolds(string form, bool possible, bool proven)
    {
        var one = HandBuiltModel.Literal(integer, 1);
        Expression element = form switch
        {
            "too large" => HandBuiltModel.Literal(integer, 300),
            "negated local" => new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, HandBuiltRefinements.Local(integer), integer),
            "unsettled sum" => new BinaryExpression(HandBuiltModel.Node(), one, BinaryOperatorKind.Add, one, integer),
            _ => one,
        };
        var written = OwnedSlotFragments.Literal(OwnedSlotFragments.Tuple(motor, integer), HandBuiltRefinements.Local(motor), element);
        var slot = OwnedSlotFragments.Tuple(poke, new StructType("Byte", "Standard", new Scope(null), null, null));
        var evidence = Representation.Check(written, slot);

        Assert.Equal(possible, evidence.CanPass);
        Assert.Equal(proven, evidence.IsProven);
    }

    [Theory]
    [InlineData("a built-in type", "a .NET interface", true)]
    [InlineData("a built-in type", "a native integer", true)]
    [InlineData("a built-in type", "a Standard struct that is a .NET type", true)]
    [InlineData("a built-in type", "a Standard abstract type that is a .NET type", true)]
    [InlineData("a built-in type", "an abstract type only its Mist declaration lists", true)]
    [InlineData("a built-in type", "a source-declared abstract type", false)]
    [InlineData("a built-in type", "another built-in type", false)]
    [InlineData("a source-declared type that lists a Standard abstract type that is a .NET type", "a .NET interface", true)]
    [InlineData("a source-declared type that lists a Standard abstract type that is a .NET type", "a source-declared abstract type", false)]
    public void SubstitutedBasesCannotRuleOutRuntimeConversions(string element, string slot, bool uncertain)
    {
        var clonable = new AbstractType("IClonable", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var sequence = new AbstractType("IEnumerable", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { ClrMetadataName = "System.Collections.IEnumerable" };
        var number = new StructType("Int32", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
        };
        var bag = OwnedSlotFragments.Class("Bag", new MemberModifiers { IsReadonly = true });
        number.BaseAbstractTypes.Add(clonable);
        bag.BaseAbstractTypes.Add(sequence);
        IMistType held = element == "a built-in type" ? number : bag;
        IMistType taken = slot switch
        {
            "a .NET interface" => new AbstractType("IFormattable", "System", new Scope(null), null, null),
            "a native integer" => new StructType("IntPtr", "System", new Scope(null), null, null),
            "a Standard struct that is a .NET type" => new StructType("Index", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            {
                Modifiers = DeclarationFragments.Public with { IsIntrinsic = true },
            },
            "a Standard abstract type that is a .NET type" => sequence,
            "an abstract type only its Mist declaration lists" => clonable,
            "a source-declared abstract type" => new AbstractType("IHas", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()),
            _ => new ClassType("String", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            {
                Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
            },
        };
        var evidence = Representation.Check(held, taken);

        Assert.Equal(uncertain ? ConversionCertainty.Possible : ConversionCertainty.Impossible, evidence.Certainty);
    }

    [Theory]
    [InlineData("a tuple", "System.IDisposable", false)]
    [InlineData("a tuple", "System.ICloneable", false)]
    [InlineData("a tuple", "System.Collections.IStructuralEquatable", true)]
    [InlineData("an array", "System.IDisposable", false)]
    [InlineData("an array", "System.IComparable", false)]
    [InlineData("an array", "System.ICloneable", true)]
    [InlineData("an array", "System.Collections.IStructuralEquatable", true)]
    public void OnlyRuntimeContractsAreSupplied(string held, string contract, bool supplied)
    {
        var separator = contract.LastIndexOf('.');
        var definition = new AbstractType(contract[(separator + 1)..], contract[..separator], new Scope(null), null, null);
        IMistType value = held == "a tuple" ? OwnedSlotFragments.Tuple(motor, integer)
            : new ConstructedType(new ClassType("Array<,>", "Standard", new Scope(null), null, null), [motor, integer]);

        Assert.Equal(supplied, Representation.Supplies(value, definition));
    }
}