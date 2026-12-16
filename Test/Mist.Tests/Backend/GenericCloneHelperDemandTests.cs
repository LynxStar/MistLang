using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// A slot whose value can hold a type parameter's value needs the generic clone helper, whatever
// spells that slot: an alias and a refinement are the type they name or narrow, and a tuple or a
// union carries each of its elements. A slot that cannot hold one is copied without the helper.
[Trait("Tier", "1")]
public sealed class GenericCloneHelperDemandTests
{
    public static TheoryData<string> GenericSlots => new()
    {
        "alias-over-parameter",
        "refined-over-parameter",
        "alias-over-refined-over-parameter",
        "tuple-with-parameter-after-a-concrete-element",
        "named-tuple-with-parameter",
        "union-nesting-a-tuple-with-parameter",
        "tuple-nesting-an-optional-parameter",
    };

    public static TheoryData<string> ConcreteSlots => new()
    {
        "concrete",
        "alias-over-concrete",
        "alias-without-an-aliased-type",
        "refined-over-concrete",
        "tuple-of-concretes",
        "empty-tuple",
        "union-of-concretes-nesting-a-tuple",
    };

    [Theory]
    [MemberData(nameof(GenericSlots))]
    public void ASlotThatCanHoldATypeParameterValueNeedsTheHelper(string shape)
    {
        Assert.True(GenericCloneEmitter.NeedsHelper(Slot(shape)));
    }

    [Theory]
    [MemberData(nameof(ConcreteSlots))]
    public void ASlotThatCannotHoldATypeParameterValueDoesNotNeedTheHelper(string shape)
    {
        Assert.False(GenericCloneEmitter.NeedsHelper(Slot(shape)));
    }

    private static IMistType Slot(string shape)
    {
        var model = new HandBuiltModel();
        var interner = model.Interner;
        var holder = HandBuiltModel.Class("Holder<>");
        var t = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        var int32 = HandBuiltModel.Struct("Int32");
        var text = model.Type("String");
        var none = model.Type("Void");

        return shape switch
        {
            "alias-over-parameter" => Alias(t),
            "refined-over-parameter" => HandBuiltModel.Refined(t, "Checked"),
            "alias-over-refined-over-parameter" => Alias(HandBuiltModel.Refined(t, "Checked")),
            "tuple-with-parameter-after-a-concrete-element" => interner.GetOrCreateTupleType([int32, text, t]),
            "named-tuple-with-parameter" => new NamedTupleType(interner.GetOrCreateTupleType([int32, t]), ["count", "item"]),
            "union-nesting-a-tuple-with-parameter" => Union(interner.GetOrCreateUnionType([interner.GetOrCreateTupleType([int32, t]), none])),
            "tuple-nesting-an-optional-parameter" => interner.GetOrCreateTupleType([int32, Union(interner.GetOrCreateUnionType([t, none]))]),
            "concrete" => int32,
            "alias-over-concrete" => Alias(text),
            "alias-without-an-aliased-type" => Alias(null),
            "refined-over-concrete" => HandBuiltModel.Refined(int32, "Positive"),
            "tuple-of-concretes" => interner.GetOrCreateTupleType([int32, text]),
            "empty-tuple" => interner.GetOrCreateTupleType([]),
            "union-of-concretes-nesting-a-tuple" => Union(interner.GetOrCreateUnionType([interner.GetOrCreateTupleType([int32, text]), none])),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };
    }

    private static TypeAlias Alias(IMistType? aliased)
    {
        return new TypeAlias("Slot", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = aliased };
    }

    // The interner returns a lone constituent bare; a case meant to reach the union arm must get a union.
    private static UnionType Union(IMistType type)
    {
        return Assert.IsType<UnionType>(type);
    }
}