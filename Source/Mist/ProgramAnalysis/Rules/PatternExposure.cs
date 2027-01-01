using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using static Mist.ProgramModel.Construction.Binding.ConvertedValue;

namespace Mist.ProgramAnalysis.Rules;

// A converted tuple must match exactly, or element by element where both tuple types are closed. A reference array can
// expose its element through a wider view, but a value array keeps the exact element storage.
internal sealed class PatternExposure(IUnionRepresentation representation, Func<IMistType, bool> isOwnedValue, CloneDerivation clones)
{
    public bool CanBe(ConvertedValue handed, IMistType name, IMistType tested)
    {
        var bound = Inner(handed.Type);
        var named = Inner(name);
        var shaped = ReferenceEquals(Ancestry.Unwrap(OptionalUnion.InnerType(handed.Type) ?? handed.Type), bound);

        return named switch
        {
            _ when bound is UnionType && !handed.Boxed => true,
            UnionType union => (handed.Boxed && Exactly(handed.As, union)) || union.Constituents.Any(member => CanBe(handed, member, tested)),
            IFunctionType => false,
            TypeParameter open when shaped && OwnedTypeArguments.NeverOwned(open, clones)
                => (!Bounding(open).Exists(OwnedTypes.IsStructStorage) || (Inner(handed.As) is ITupleType or UnionType && !isOwnedValue(handed.As)))
                    && Bounds(open).All(limit => CanBe(handed, limit, tested)),
            ITupleType tuple => !shaped || (!handed.Boxed && Inner(handed.As) is ITupleType
                && ((Exactly(handed.As, tuple) && !Apart(representation, tested, handed.As, tuple)) || (Decided(tested, tuple) && ElementsCanBe(handed, tuple, tested)))),
            _ when Indexability.ArrayElement(named) is { } item => shaped && !handed.Boxed && bound switch
            {
                TypeParameter => !OwnedTypes.IsStructStorage(bound) && Covers(bound, item),
                _ => Indexability.ArrayElement(bound) is { } held && Covers(held, item),
            },
            _ => Generic(named) switch
            {
                ClassType { IsSealed: false, DeclarationNode: null } supplied => representation.Base(supplied) switch
                {
                    SuppliedBase.Object => true,
                    SuppliedBase.ValueType => !shaped || handed.Boxed || !OwnedTypes.IsReferenceStorage(bound),
                    SuppliedBase.Array => !shaped || (!handed.Boxed && (bound is TypeParameter || Indexability.ArrayElement(bound) is not null)),
                    _ => false,
                },
                ConcreteType => false,
                AbstractType contract => !shaped || (!handed.Boxed && bound switch
                {
                    TypeParameter => true,
                    ITupleType => SuppliesContract(bound, contract) && Arguments(named).All(argument => Exactly(handed.As, argument)),
                    _ when Indexability.ArrayElement(bound) is { } held
                        => SuppliesContract(bound, contract) && Arguments(named).All(argument => Covers(held, argument)),
                    _ => OwnedDeclarations.IsOwned(bound) ? PatternAnalyzer.CanMatch(bound, named, interner: null) : PatternAnalyzer.Underived(bound, contract),
                }),
                _ => true,
            },
        };
    }

    private static bool Decided(IMistType tested, ITupleType name)
    {
        return Inner(tested) is ITupleType && !CastAnalyzer.TypeParameters(tested).Concat(CastAnalyzer.TypeParameters(name)).Any();
    }

    private bool ElementsCanBe(ConvertedValue handed, ITupleType name, IMistType tested)
    {
        return Inner(handed.Type) is ITupleType held && held.ElementTypes.Count == name.ElementTypes.Count
            && Enumerable.Range(0, held.ElementTypes.Count).All(index => isOwnedValue(held.ElementTypes[index])
                ? At(representation, handed, index).Any(leaf => CanBe(leaf, name.ElementTypes[index], ElementAt(tested, held, index) ?? name.ElementTypes[index]))
                : PatternAnalyzer.CanMatch(held.ElementTypes[index], name.ElementTypes[index], interner: null));
    }

    private bool Exactly(IMistType met, IMistType name)
    {
        return (Inner(met), Inner(name)) switch
        {
            (ITupleType left, ITupleType right) => left.ElementTypes.Count == right.ElementTypes.Count
                && left.ElementTypes.Zip(right.ElementTypes).All(pair => Exactly(pair.First, pair.Second)),
            var (left, right) => !isOwnedValue(met) && (Unsettled(left) || Unsettled(right) || (representation.Rooted(left) && representation.Rooted(right))
                || ConversionRelation.IsIdentity(left, right)
                || ConversionClassifier.AgreesUpToUnknownValues(left, right) || ConversionClassifier.AgreesUpToUnknownValues(right, left)),
        };
    }

    private static bool Unsettled(IMistType type)
    {
        return type is not UnknownType && (Comparability.IsIndeterminate(type) || CastAnalyzer.TypeParameters(type).Any());
    }

    private bool Covers(IMistType element, IMistType name)
    {
        var held = Inner(element);
        var named = Inner(name);

        if(!isOwnedValue(element) || ConversionRelation.IsIdentity(held, named) || (named is TypeParameter free && !OwnedTypeArguments.NeverOwned(free, clones)))
        {
            return true;
        }

        if(held is UnionType || OwnedTypes.IsStructStorage(held))
        {
            return false;
        }

        return named switch
        {
            UnionType or ITupleType or IFunctionType => false,
            TypeParameter open => !Bounding(open).Exists(OwnedTypes.IsStructStorage) && Bounds(open).All(limit => Covers(element, limit)),
            _ when Indexability.ArrayElement(named) is { } item
                => held is TypeParameter ? Covers(element, item) : Indexability.ArrayElement(held) is { } inner && Covers(inner, item),
            _ => Generic(named) switch
            {
                ClassType { IsSealed: false, DeclarationNode: null } supplied
                    => representation.Base(supplied) == SuppliedBase.Object
                        || (representation.Base(supplied) == SuppliedBase.Array && (held is TypeParameter || Indexability.ArrayElement(held) is not null)),
                ConcreteType => false,
                AbstractType contract => held is TypeParameter || (Indexability.ArrayElement(held) is { } inner
                    ? SuppliesContract(held, contract) && Arguments(named).All(argument => Covers(inner, argument))
                    : PatternAnalyzer.IsAlways(held, named)),
                _ => true,
            },
        };
    }

    private static List<TypeParameter> Bounding(TypeParameter open)
    {
        List<TypeParameter> chain = [open];

        for(var next = 0; next < chain.Count; next++)
        {
            chain.AddRange(Limits(chain[next]).OfType<TypeParameter>().Where(bound => !chain.Contains(bound)));
        }

        return chain;
    }

    private static IEnumerable<IMistType> Limits(TypeParameter open)
    {
        return open.ConstraintsList.OfType<TypeConstraint>().Select(bounded => Inner(bounded.ConstraintType));
    }

    private static IEnumerable<IMistType> Bounds(TypeParameter open)
    {
        return Bounding(open).SelectMany(Limits).Where(bound => Indexability.ArrayElement(bound) is null && Generic(bound) is ConcreteType or AbstractType);
    }

    private bool SuppliesContract(IMistType held, AbstractType contract)
    {
        return contract.DeclarationNode is null ? representation.Supplies(held, contract) : PatternAnalyzer.Underived(held, contract);
    }

    private static IReadOnlyList<IMistType> Arguments(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.TypeArguments : [];
    }

    private static IMistType Generic(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}