using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal enum PlainEntry
{
    None,
    Factory,
    Conversion,
    Arm,
}

/// <summary>
/// Whether a value enters a union as a constituent that states no refinement, so that it owes no proof.
/// <see cref="Takes"/> answers where C# picks that constituent by itself, following the choice emission makes: a
/// constituent C# cannot declare a conversion for, being abstract or spelled as another is, has a factory, which a
/// <see cref="PlainEntry.Factory"/> position calls for the one plain constituent the value reaches, and otherwise C#
/// converts to the most specific of the rest. C# would enter an unproven <c>int</c> into <c>Small | long</c> as the
/// <c>int</c>-based Small, so there <see cref="Admits"/> names the constituent for emission to spell. An object
/// stays an instance of its plain class or abstract whichever constituent it entered as. The result of a declared
/// operator is widened by its own conversion, which calls the factory at every position. C# may give a switch's
/// arms one type before any enters the union, so an <see cref="PlainEntry.Arm"/> has its constituent spelled even
/// where Takes holds. An object that fits several unrelated constituents has none to spell and enters by itself.
/// </summary>
internal static class PlainConstituent
{
    public static bool Takes(IMistType target, Expression value, PlainEntry entry)
    {
        if(entry is PlainEntry.None or PlainEntry.Arm || target is not UnionType union || value.Type is ErrorType
            || (entry == PlainEntry.Conversion && Bare(value.Type) is ITupleType && TupleEntry.HoldsRefinedSlot(union)))
        {
            return false;
        }

        var callsFactory = entry == PlainEntry.Factory || value is ImplicitConversionExpression { Operator: not null };
        if(Entering(value.Type, union, callsFactory) is not { } from)
        {
            return false;
        }

        var reached = union.Constituents.Where(constituent => Reaches(from, constituent) || ConstantConversion.Fits(value, constituent)).ToList();
        var plain = reached.Where(IsPlain).ToList();
        if(callsFactory && Claimed(from, plain) is { } claimed && NeedsFactory(union, claimed))
        {
            return true;
        }

        var entered = Preferred(from, [.. reached.Where(constituent => !NeedsFactory(union, constituent))]);

        return entered is not null && (IsPlain(entered) || (!Requirement.IsIntegral(Bare(from)) && plain.Exists(constituent => Definition(constituent) is ClassType or AbstractType)));
    }

    public static IMistType? Converted(Expression value, UnionType union)
    {
        return Entering(value.Type, union, callsFactory: false) is { } from
            ? Preferred(from, [.. union.Constituents.Where(constituent => !NeedsFactory(union, constituent)
                && (Reaches(from, constituent) || ConstantConversion.Fits(value, constituent)))])
            : null;
    }

    public static bool EntersAlone(Expression value, UnionType union)
    {
        var from = Bare(value.Type);
        var reached = union.Constituents.Where(constituent => Reaches(from, constituent) || ConstantConversion.Fits(value, constituent)).ToList();
        var plain = reached.Where(IsPlain).ToList();

        return from is UnionType || EnumClosings.Underlying(from) is not null || plain.Count < 2
            || (Claimed(from, plain) is { } claimed && NeedsFactory(union, claimed))
            || Preferred(from, [.. plain.Where(constituent => !NeedsFactory(union, constituent))]) is not null
            || reached.Exists(constituent => !IsPlain(constituent) && RefinementDecision.Satisfies(value, constituent));
    }

    public static (Expression Optional, IMistType Payload)? Present(Expression value, IMistType target)
    {
        var optional = value is ImplicitConversionExpression { Operator: null } conversion ? conversion.Operand : value;
        return target is UnionType union && OptionalUnion.ContainsVoid(union) && !OptionalUnion.IsOptional(union)
            && OptionalUnion.InnerType(ConversionClassifier.Normalized(optional.Type, interner: null)) is { } payload
                ? (optional, payload)
                : null;
    }

    public static IMistType? Preferred(IMistType from, List<IMistType> constituents)
    {
        return constituents.Find(constituent => Same(from, constituent)) ?? MostSpecific(constituents);
    }

    public static bool Admits(IMistType target, Expression value, PlainEntry entry, out IMistType? spelled)
    {
        spelled = null;
        var taken = Takes(target, value, entry == PlainEntry.Arm ? PlainEntry.Factory : entry);
        if(value is ImplicitConversionExpression { Operator: not null } || (taken && entry != PlainEntry.Arm))
        {
            return taken;
        }

        spelled = entry != PlainEntry.None && target is UnionType union && value.Type is not ErrorType ? Spelled(value, union) : null;
        return spelled is not null || taken;
    }

    private static IMistType? Spelled(Expression value, UnionType union)
    {
        var free = union.Constituents.Where(constituent => IsPlain(constituent) && Casts(value.Type, constituent) && Reaches(value.Type, constituent)).ToList();
        var constant = union.Constituents.Where(constituent => IsPlain(constituent) && ConstantConversion.Fits(value, constituent));

        return free.Find(constituent => Same(value.Type, constituent)) ?? MostSpecific([.. free.Union(constant)]) ?? MostSpecific(free);
    }

    private static bool Casts(IMistType from, IMistType to)
    {
        return Same(from, to) || Requirement.IsIntegral(Bare(to)) || RealRequirement.KindOf(to) is not null || Definition(to) is ClassType or AbstractType;
    }

    private static IMistType? MostSpecific(List<IMistType> constituents)
    {
        return constituents.Find(constituent => constituents.TrueForAll(other => ReferenceEquals(constituent, other) || Reaches(constituent, other)));
    }

    private static IMistType? Entering(IMistType type, UnionType union, bool callsFactory)
    {
        return EnumClosings.Underlying(Bare(type)) is not { } underlying || union.Constituents.Any(constituent => Same(type, constituent)) ? type
            : callsFactory ? underlying
            : null;
    }

    private static IMistType? Claimed(IMistType from, List<IMistType> plain)
    {
        return plain.Find(constituent => Same(from, constituent))
            ?? (plain.Where(constituent => Reaches(from, constituent)).ToList() is [var only] ? only : null);
    }

    private static bool NeedsFactory(UnionType union, IMistType constituent)
    {
        return Definition(constituent) is AbstractType
            || union.Constituents.Any(other => !ReferenceEquals(other, constituent) && (SharesSpelling(other, constituent) || SharesSpelling(constituent, other)));
    }

    private static bool SharesSpelling(IMistType left, IMistType right)
    {
        return Same(left, right) || ConversionClassifier.AgreesUpToUnknownValues(Bare(left), Bare(right));
    }

    internal static bool Reaches(IMistType from, IMistType to)
    {
        var (source, target) = (Bare(from), Bare(to));

        return ConversionClassifier.IsFree(source, target, interner: null) && !ConversionRelation.CopiesAClone(source, target)
            && !(Definition(source) is ConcreteType { IsIntrinsic: true } && Definition(target).FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName);
    }

    private static bool IsPlain(IMistType constituent)
    {
        return Requirement.Refined(constituent) is null;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(Bare(left), Bare(right));
    }

    private static IMistType Bare(IMistType type)
    {
        return ConversionClassifier.Normalized(Requirement.Unrefined(type), interner: null);
    }

    private static IMistType Definition(IMistType type)
    {
        return Bare(type) is ConstructedType constructed ? constructed.Definition : Bare(type);
    }
}