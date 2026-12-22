using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The union member a tuple is in once its conversion ran, which is the one member whose test then passes. The emitted
/// C# decides it, not Mist's classification. Members spelled alike have no conversion operator: one is entered by the
/// factory the Mist types name, the identical member or else the only one reached for free. Every other member is an
/// operator the C# compiler chooses among by the emitted types: the one spelled like the value, else the one that
/// converts to every other the value reaches. There a refinement is its base, unknown is System.Object, a .NET
/// interface follows its declared variance, and a written constant reaches each integral type that holds it.
/// <see cref="Passes(IMistType, IMistType)"/> answers null where the emitted conversion is not decided here, and a
/// tuple no member is certain for is taken to be in any member it may reach.
/// </summary>
internal static partial class UsesTable
{
    private static IReadOnlyList<IMistType> Entered(Leaf leaf, IMistType target)
    {
        if(Inner(leaf.As) is not ITupleType held)
        {
            return [leaf.As];
        }

        if(Inner(target) is not UnionType union)
        {
            return Inner(target) is ITupleType tuple && tuple.ElementTypes.Count == held.ElementTypes.Count ? [tuple] : [leaf.As];
        }

        var members = union.Constituents.Select(Inner).OfType<ITupleType>().Where(member => member.ElementTypes.Count == held.ElementTypes.Count).ToList();
        var alike = members.FindAll(member => members.Exists(other => !ReferenceEquals(other, member) && Spelt(other, member)));
        var free = union.Constituents.Where(member => ConversionClassifier.IsFree(held, member, interner: null)).Select(Inner).ToList();
        var named = free.FindAll(member => ConversionClassifier.Classify(held, member) is ConversionKind.Identity) is [var same] ? [same]
            : free.Count == 1 ? free
            : [];

        if(named.Exists(factory => alike.Exists(member => ReferenceEquals(member, factory))))
        {
            return named;
        }

        var reached = members.FindAll(member => !alike.Contains(member) && Passes(leaf, member) != false);
        var narrowest = reached.FindAll(member => reached.TrueForAll(other => Passes(member, other) != false));
        IReadOnlyList<IMistType> chosen = reached.FindAll(member => Spelt(held, member)) is [var spelled] ? [spelled]
            : narrowest is [var one] && Passes(leaf, one) == true && reached.TrueForAll(other => Passes(one, other) == true) ? [one]
            : reached;

        return chosen.Count == 0 ? [leaf.As] : chosen;
    }

    private static bool Apart(IMistType tested, IMistType met, IMistType name)
    {
        return Inner(tested) is UnionType union && union.Constituents.Any(member => Spelt(member, met)
            && ConversionClassifier.Classify(member, name) is ConversionKind.Identity && ConversionClassifier.Classify(member, met) is not ConversionKind.Identity);
    }

    private static bool? Passes(Leaf leaf, ITupleType member)
    {
        return leaf.Written is { } literal && ReferenceEquals(leaf.As, literal.Type)
            ? Passes(literal, member)
            : Passes(leaf.As, member);
    }

    private static bool? Passes(Expression written, IMistType slot)
    {
        if(written is TupleLiteralExpression literal && Spelling(slot) is ITupleType tuple)
        {
            return literal.Elements.Count == tuple.ElementTypes.Count
                ? Every(literal.Elements.Select((element, index) => Passes(element, tuple.ElementTypes[index])))
                : false;
        }

        return Passes(written.Type, slot) switch
        {
            false when ConstantConversion.Fits(written, Spelling(slot)) => true,
            false when written is not (LiteralExpression or LocalReferenceExpression or MemberAccessExpression or InvocationExpression or NewExpression) => null,
            var passed => passed,
        };
    }

    private static bool? Passes(IMistType from, IMistType to)
    {
        var (held, slot) = (Spelling(from), Spelling(to));

        if(Rooted(slot) || Spelt(held, slot))
        {
            return true;
        }

        if(held is ITupleType left && slot is ITupleType right)
        {
            return left.ElementTypes.Count == right.ElementTypes.Count ? Every(left.ElementTypes.Zip(right.ElementTypes, Passes)) : false;
        }

        if(ConversionRelation.WidensNumerically(held.FullyQualifiedName, slot.FullyQualifiedName))
        {
            return true;
        }

        if(Rooted(held))
        {
            return false;
        }

        if(!Nominal(held) || !Nominal(slot))
        {
            return null;
        }

        return Derives(held, slot) ? true
            : Closed(held, slot) && !Operated(held, slot) && !Converts(held, slot) ? false
            : null;
    }

    private static bool? Every(IEnumerable<bool?> passed)
    {
        var all = passed.ToList();

        return all.Contains(false) ? false : all.Contains(null) ? null : true;
    }

    private static bool Converts(IMistType from, IMistType to)
    {
        return ConversionClassifier.Classify(from, to) is ConversionKind.Identity or ConversionKind.Implicit;
    }

    private static IMistType Spelling(IMistType type)
    {
        var plain = Requirement.Unrefined(type);

        return OptionalUnion.InnerType(plain) is { } held && Spelling(held) is var inner && (Rooted(inner) || Generic(inner) is ClassType or AbstractType)
            ? inner
            : plain;
    }

    private static bool Rooted(IMistType type)
    {
        return type is UnknownType or ClassType { FullyQualifiedName: ClrRoot };
    }

    private static bool Spelt(IMistType left, IMistType right)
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

    private static bool Nominal(IMistType type)
    {
        return Generic(type) is ClassType or StructType or AbstractType
            && ResultTypes.Of(type) is null
            && Arguments(type).All(argument => Rooted(Spelling(argument)) || Nominal(Spelling(argument)));
    }

    private static bool Operated(IMistType held, IMistType slot)
    {
        return ConversionRelation.DeclaredOn(held).Concat(ConversionRelation.DeclaredOn(slot))
            .Any(declared => declared.Operator.IsImplicit && Spelling(declared.Result) is var result
                && (!Nominal(result) || Spelt(result, slot) || Derives(result, slot) || ConversionRelation.WidensNumerically(result.FullyQualifiedName, slot.FullyQualifiedName)));
    }

    private static bool Closed(IMistType held, IMistType slot)
    {
        return (Generic(held), Generic(slot)) switch
        {
            (_, StructType or ClassType { IsSealed: true }) => true,
            (AbstractType, ClassType) => true,
            (MemberType { DeclarationNode: not null }, MemberType { DeclarationNode: not null } or AbstractType) => true,
            _ => false,
        };
    }

    private static bool Derives(IMistType held, IMistType slot)
    {
        List<IMistType> above = [held];

        for(var next = 0; next < above.Count; next++)
        {
            above.AddRange(ConversionRelation.Bases(above[next]).Where(wider => !above.Exists(seen => Spelt(seen, wider))));
        }

        return above.Exists(wider => Spelt(wider, slot) || Varies(wider, slot));
    }

    private static bool Varies(IMistType held, IMistType slot)
    {
        return held is ConstructedType { Definition: MemberType { DeclarationNode: null } contract } from && slot is ConstructedType to
            && ConversionRelation.IsIdentity(contract, to.Definition) && from.TypeArguments.Count == to.TypeArguments.Count
            && contract.TypeParametersList.Count == from.TypeArguments.Count
            && Enumerable.Range(0, from.TypeArguments.Count).All(index => (from.TypeArguments[index], to.TypeArguments[index]) switch
            {
                var (given, taken) when Spelt(given, taken) => true,
                var (given, taken) when contract.TypeParametersList[index].ClrDeclaresOut => Refers(given, taken),
                var (given, taken) when contract.TypeParametersList[index].ClrDeclaresIn => Refers(taken, given),
                _ => false,
            });
    }

    private static bool Refers(IMistType from, IMistType to)
    {
        var (held, slot) = (Spelling(from), Spelling(to));

        return Generic(held) is ClassType or AbstractType && (Rooted(slot) || Derives(held, slot));
    }
}