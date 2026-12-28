using System.Collections.Frozen;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

// A substituted declaration may list bases the runtime type lacks or omit bases it has. A path
// through that declaration alone can neither establish nor exclude a conversion.
internal sealed class UnionRepresentation : IUnionRepresentation
{
    public static UnionRepresentation Instance { get; } = new();

    private const string ClrRoot = "System.Object";

    private static readonly FrozenSet<string> TupleContracts = new[]
    {
        "System.IComparable", "System.IComparable<>", "System.IEquatable<>", "System.Collections.IStructuralComparable",
        "System.Collections.IStructuralEquatable", "System.Runtime.CompilerServices.ITuple",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ArrayContracts = new[]
    {
        "System.ICloneable", "System.Collections.IList", "System.Collections.ICollection", "System.Collections.IEnumerable",
        "System.Collections.IStructuralComparable", "System.Collections.IStructuralEquatable", "System.Collections.Generic.IList<>",
        "System.Collections.Generic.ICollection<>", "System.Collections.Generic.IEnumerable<>",
        "System.Collections.Generic.IReadOnlyList<>", "System.Collections.Generic.IReadOnlyCollection<>",
    }.ToFrozenSet(StringComparer.Ordinal);

    public SuppliedBase Base(ClassType type)
    {
        return type.FullyQualifiedName switch
        {
            ClrRoot => SuppliedBase.Object,
            "System.ValueType" => SuppliedBase.ValueType,
            "System.Array" => SuppliedBase.Array,
            _ => SuppliedBase.None,
        };
    }

    public bool Supplies(IMistType held, AbstractType contract)
    {
        return held is ITupleType ? TupleContracts.Contains(contract.FullyQualifiedName)
            : Indexability.ArrayElement(held) is not null && ArrayContracts.Contains(contract.FullyQualifiedName);
    }

    public bool ResolvesAmbiguity(IMistType source, List<IMistType> fits)
    {
        var distinct = fits.FindAll(member => !fits.Exists(other => !ReferenceEquals(member, other) && EmittedType.IsSame(member, other, interner: null)));
        return distinct.Exists(member => EmittedType.IsSame(source, member, interner: null)
            || distinct.TrueForAll(other => StandardConversion.Exists(member, other, interner: null)));
    }

    public ConversionEvidence Check(Expression written, IMistType slot)
    {
        if(written is TupleLiteralExpression literal && Spelling(slot) is ITupleType tuple)
        {
            return literal.Elements.Count == tuple.ElementTypes.Count
                ? ConversionEvidence.Weakest(literal.Elements.Zip(tuple.ElementTypes, Check))
                : ConversionEvidence.Impossible(ConversionReason.Parts);
        }

        var conversion = Check(written.Type, slot);
        if(conversion.CanPass)
        {
            return conversion;
        }

        if(ConstantConversion.Fits(written, Spelling(slot)))
        {
            return ConversionEvidence.Proven(ConversionReason.Constant);
        }

        return written is LiteralExpression or LocalReferenceExpression or MemberAccessExpression or InvocationExpression or NewExpression
            ? conversion : ConversionEvidence.Possible(ConversionReason.Constant);
    }

    public ConversionEvidence Check(IMistType from, IMistType to)
    {
        var (held, slot) = (Spelling(from), Spelling(to));

        if(Spelt(held, slot))
        {
            return ConversionEvidence.Proven(ConversionReason.Identity);
        }

        if(Rooted(slot))
        {
            return ConversionEvidence.Proven(ConversionReason.Assignable);
        }

        if(held is ITupleType left && slot is ITupleType right)
        {
            return left.ElementTypes.Count == right.ElementTypes.Count
                ? ConversionEvidence.Weakest(left.ElementTypes.Zip(right.ElementTypes, Check))
                : ConversionEvidence.Impossible(ConversionReason.Parts);
        }

        if(ConversionRelation.WidensNumerically(held.FullyQualifiedName, slot.FullyQualifiedName))
        {
            return ConversionEvidence.Proven(ConversionReason.Numeric);
        }

        if(Rooted(held))
        {
            return ConversionEvidence.Impossible();
        }

        if(!Nominal(held) || !Nominal(slot))
        {
            return ConversionEvidence.Possible(ConversionReason.Assignable);
        }

        var ancestry = Derives(held, slot);
        if(ancestry.CanPass)
        {
            return ancestry;
        }

        return !Closed(held, slot) ? ConversionEvidence.Possible(ConversionReason.ForeignType)
            : Operated(held, slot) ? ConversionEvidence.Possible(ConversionReason.Operator)
            : ConversionEvidence.PossibleIf(ConversionReason.Assignable, Converts(held, slot));
    }

    private static bool Converts(IMistType from, IMistType to)
    {
        return ConversionClassifier.Classify(from, to) is ConversionKind.Identity or ConversionKind.Implicit;
    }

    private IMistType Spelling(IMistType type)
    {
        var plain = UnionMembers.Unwrapped(type);

        return OptionalUnion.InnerType(plain) is { } held && Spelling(held) is var inner && (Rooted(inner) || Generic(inner) is ClassType or AbstractType)
            ? inner
            : plain;
    }

    public bool Rooted(IMistType type)
    {
        return type is UnknownType or ClassType { FullyQualifiedName: ClrRoot };
    }

    public bool Spelt(IMistType left, IMistType right)
    {
        return (Spelling(left), Spelling(right)) switch
        {
            var (held, slot) when ReferenceEquals(held, slot) || (Rooted(held) && Rooted(slot)) => true,
            (ITupleType held, ITupleType slot) => held.ElementTypes.Count == slot.ElementTypes.Count && held.ElementTypes.Zip(slot.ElementTypes, Spelt).All(same => same),
            (ConstructedType held, ConstructedType slot) => ConversionRelation.IsIdentity(held.Definition, slot.Definition)
                && held.TypeArguments.Count == slot.TypeArguments.Count && held.TypeArguments.Zip(slot.TypeArguments, Spelt).All(same => same),
            var (held, slot) => ConversionRelation.IsIdentity(held, slot),
        };
    }

    private bool Nominal(IMistType type)
    {
        return Generic(type) is ClassType or StructType or AbstractType
            && ResultTypes.Of(type) is null
            && Arguments(type).All(argument => Rooted(Spelling(argument)) || Nominal(Spelling(argument)));
    }

    private bool Operated(IMistType held, IMistType slot)
    {
        return ConversionRelation.DeclaredOn(held).Concat(ConversionRelation.DeclaredOn(slot))
            .Any(declared => declared.Operator.IsImplicit && Spelling(declared.Result) is var result
                && (!Nominal(result) || Spelt(result, slot) || Derives(result, slot).CanPass || ConversionRelation.WidensNumerically(result.FullyQualifiedName, slot.FullyQualifiedName)));
    }

    private bool Closed(IMistType held, IMistType slot)
    {
        return (Generic(held), Generic(slot)) switch
        {
            var (from, to) when Opaque(from) || Opaque(to) => false,
            (_, StructType or ClassType { IsSealed: true }) => true,
            (AbstractType, ClassType) => true,
            (MemberType { DeclarationNode: not null }, MemberType { DeclarationNode: not null }) => true,
            (MemberType { DeclarationNode: not null } from, AbstractType) => !Substituted(from) && !Above(held, emitted: false).Exists(Opaque),
            _ => false,
        };
    }

    private static bool Substituted(IMistType type)
    {
        return Generic(type) is MemberType { DeclarationNode: not null } declared && (declared.ClrMetadataName is not null || declared is ConcreteType { IsIntrinsic: true });
    }

    private static bool Opaque(IMistType type)
    {
        return Generic(type) is var declared && (declared.FullyQualifiedName is "System.IntPtr" or "System.UIntPtr"
            || (Substituted(declared) && !WellKnownTypes.PrimitiveTypes.Any(primitive => primitive.FullyQualifiedName == declared.FullyQualifiedName)));
    }

    private List<IMistType> Above(IMistType held, bool emitted)
    {
        List<IMistType> above = [held];

        for(var next = 0; next < above.Count; next++)
        {
            if(!emitted || !Substituted(above[next]))
            {
                above.AddRange(ConversionRelation.Bases(above[next]).Where(wider => !above.Exists(seen => Spelt(seen, wider))));
            }
        }

        return above;
    }

    private ConversionEvidence Derives(IMistType held, IMistType slot)
    {
        var emitted = Above(held, emitted: true).Select(reached).FirstOrDefault(answer => answer.IsProven);
        return emitted.IsProven ? emitted
            : ConversionEvidence.PossibleIf(ConversionReason.ForeignType, Above(held, emitted: false).Any(wider => reached(wider).CanPass));

        ConversionEvidence reached(IMistType wider)
        {
            return Spelt(wider, slot) ? ConversionEvidence.Proven(ConversionReason.Reference) : Varies(wider, slot);
        }
    }

    private ConversionEvidence Varies(IMistType held, IMistType slot)
    {
        return held is ConstructedType { Definition: MemberType { DeclarationNode: null } contract } from && slot is ConstructedType to
            && ConversionRelation.IsIdentity(contract, to.Definition) && from.TypeArguments.Count == to.TypeArguments.Count
            && contract.TypeParametersList.Count == from.TypeArguments.Count
            ? ConversionEvidence.Weakest(Enumerable.Range(0, from.TypeArguments.Count).Select(index => (from.TypeArguments[index], to.TypeArguments[index]) switch
            {
                var (given, taken) when Spelt(given, taken) => ConversionEvidence.Proven(ConversionReason.Identity),
                var (given, taken) when contract.TypeParametersList[index].ClrDeclaresOut => Refers(given, taken),
                var (given, taken) when contract.TypeParametersList[index].ClrDeclaresIn => Refers(taken, given),
                _ => ConversionEvidence.Impossible(ConversionReason.Variance),
            }))
            : ConversionEvidence.Impossible(ConversionReason.Variance);
    }

    private ConversionEvidence Refers(IMistType from, IMistType to)
    {
        var (held, slot) = (Spelling(from), Spelling(to));

        return Generic(held) is not (ClassType or AbstractType) ? ConversionEvidence.Impossible(ConversionReason.Reference)
            : Rooted(slot) ? ConversionEvidence.Proven(ConversionReason.Reference)
            : Derives(held, slot);
    }

    private static IReadOnlyList<IMistType> Arguments(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.TypeArguments : [];
    }

    private static IMistType Generic(IMistType type)
    {
        return EmittedType.Definition(type)!;
    }
}