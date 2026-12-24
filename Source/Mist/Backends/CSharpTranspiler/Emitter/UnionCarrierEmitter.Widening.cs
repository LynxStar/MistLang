using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnionCarrierEmitter
{
    private sealed record Widened(UnionType Narrow, UnionType Wide, List<WideningArm> Arms, bool Reaches)
    {
        public bool ConvertsAs(Widened other)
        {
            return Arms.ToHashSet().SetEquals(other.Arms);
        }
    }

    private readonly record struct WideningArm(string Name, string Entry);

    private static string Joined(List<WideningArm> arms, string held)
    {
        return string.Join(" : ", arms.Select((arm, index) => index == arms.Count - 1 ? arm.Entry : $"{held}.Is{arm.Name} ? {arm.Entry}"));
    }

    /// <summary>
    /// Several Mist unions share a carrier, as <c>Adult | string</c> and <c>int | string</c> do, and C# takes one
    /// operator per pair of carriers, so one spelling answers for it: the one the carrier is emitted from, else the only
    /// one whose constituents are all the wider union's, else the only one that converts. <see cref="Entering"/> converts
    /// a value of any other where it is used. A constituent that is not one of the wider union's reaches the one it
    /// converts to, in an operator the narrower carrier declares where the wider is the more accessible, since C# lets no
    /// operator name a type less accessible than its own. C# compiles every operator, used or not, so a pair whose
    /// payload no C# cast converts gets none.
    /// </summary>
    private static Widened? Widening(UnionCarriers.Carrier source, UnionCarriers.Carrier destination)
    {
        if(WideningArms(destination.Own(), source.Union, destination.Union, UnionStorage.Members(destination.Union)) is { } own)
        {
            return new Widened(source.Union, destination.Union, own, Reaches: false);
        }

        var spelled = source.Spelled.SelectMany(narrow => destination.Spelled.Select(wide => Widening(narrow, wide, destination))).OfType<Widened>().ToList();
        var within = spelled.Where(pair => !pair.Reaches).ToList();
        return (within.Count > 0 ? within : spelled) is [var first, .. var rest] && rest.TrueForAll(first.ConvertsAs) ? first : null;
    }

    private static Widened? Widening(UnionType narrow, UnionType wide, UnionCarriers.Carrier destination)
    {
        var entries = Entries(destination, wide);
        return WideningArms(destination.Own(), narrow, wide, entries) is { } arms ? new Widened(narrow, wide, arms, Reaches: false)
            : ReachingArms(narrow, wide, entries, destination) is { } reaching ? new Widened(narrow, wide, reaching, Reaches: true)
            : null;
    }

    public static (string Opening, string Closing)? Entering(
        UnionType narrow, UnionCarriers.Carrier source, UnionType wide, UnionCarriers.Carrier destination)
    {
        if(source.Name == destination.Name
            ? KeepsTags(narrow, wide, destination)
            : Widening(narrow, wide, destination) is not { } stated || (Widening(source, destination) is { } declared && declared.ConvertsAs(stated)))
        {
            return null;
        }

        var held = BodyEmitter.TemporaryName();
        return ReachingArms(narrow, wide, Entries(destination, wide), destination, held) is { } arms
            ? ("(", $" is var {held} ? {Joined(arms, held)} : default)")
            : null;
    }

    private static bool KeepsTags(UnionType narrow, UnionType wide, UnionCarriers.Carrier shared)
    {
        if(ReferenceEquals(narrow, wide) || UnionTypeKey.Of(narrow) == UnionTypeKey.Of(wide))
        {
            return true;
        }

        var slots = Entries(shared, wide);
        return Entries(shared, narrow).All(entry =>
            entry.Constituents.All(member => Reached(member, slots, cast: false) is not { } reached || reached.Tag == entry.Tag));
    }

    private static IReadOnlyList<UnionStorage.Entry> Entries(UnionCarriers.Carrier carrier, UnionType spelled)
    {
        if(ReferenceEquals(carrier.Union, spelled))
        {
            return UnionStorage.Members(spelled);
        }

        var tags = UnionStorage.Members(carrier.Union).ToDictionary(entry => UnionCarrierNames.ConstituentName(entry.Member, carrier.Union), entry => entry.Tag, StringComparer.Ordinal);
        return [.. UnionStorage.Members(spelled).Select(entry => entry with { Tag = tags[UnionCarrierNames.ConstituentName(entry.Member, spelled)] })];
    }

    private static void EmitReachedFrom(UnionCarriers.Carrier carrier, IEnumerable<UnionCarriers.Carrier> carriers, CSharpWriter writer)
    {
        foreach(var destination in carriers)
        {
            if(destination.Name == carrier.Name || Declares(destination, carrier) || !Declares(carrier, destination)
                || Widening(carrier, destination) is not { Reaches: true } chosen
                || ReachingArms(chosen.Narrow, chosen.Wide, Entries(destination, chosen.Wide), destination, "value") is not { } arms)
            {
                continue;
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static implicit operator {destination.Reference()}({carrier.Own()} value)");
            writer.WriteLine($"    => {Joined(arms, "value")};");
        }
    }

    private static bool Declares(UnionCarriers.Carrier carrier, UnionCarriers.Carrier other)
    {
        if(carrier.Site is not { } site)
        {
            return other.Site is null && (other.Access() == Accessibility.Public || carrier.Access() != Accessibility.Public)
                && other.Confined.All(part => carrier.Confined.Any(own => own.FullyQualifiedName == part.FullyQualifiedName));
        }

        if(carrier.Access() == Accessibility.Private && !site.AssemblyAccess)
        {
            return other.Site is null || site.CanName(other.Site, other.Access());
        }

        return other.Site is not { } target ? site.IsAssemblyOnly || other.Access() == Accessibility.Public
            : target == site || (site.IsAssemblyOnly && target with { IsAssemblyOnly = true } == site);
    }

    private static List<WideningArm>? ReachingArms(
        UnionType narrow, UnionType wide, IReadOnlyList<UnionStorage.Entry> destination, UnionCarriers.Carrier carrier, string? outside = null)
    {
        var held = outside ?? "value";
        var source = UnionStorage.Members(narrow);
        var arms = new List<WideningArm>(source.Count);
        foreach(var entry in source)
        {
            var reached = entry.Constituents.Select(member => Reached(member, destination, cast: outside is not null)).Distinct().ToList();
            if(reached is not [{ } target])
            {
                return null;
            }

            var name = UnionCarrierNames.ConstituentName(entry.Member, narrow);
            arms.Add(new WideningArm(name, Rewrapped(entry.Member, target, wide, carrier, outside, $"{held}.As{name}")));
        }

        return arms;
    }

    private static string Rewrapped(
        IMistType source, UnionStorage.Entry target, UnionType wide, UnionCarriers.Carrier carrier, string? outside, string value)
    {
        var located = StoredLocations.InCarrier(source) && BodyEmitter.SameLocationType(source, target.Member);
        if(outside is null)
        {
            return $"new {carrier.Own()}({target.Tag}, {(located ? StoredLocations.StoresInline(wide) ? "value.Payload" : "value.SharedPayload" : ReachedPayload(value, source, target.Member))})";
        }

        if(located)
        {
            return $"{carrier.Reference()}.{UnionCarrierNames.SharedEntry}({target.Tag}, {outside}.SharedPayload)";
        }

        var payload = ReachedPayload(value, source, target.Member);
        return UnionEntry.NeedsFactory(wide, target.Member)
            ? $"{carrier.Reference()}.{UnionCarrierNames.EntryFactory(target.Member, wide)}({payload})"
            : $"({carrier.Reference()})({payload})";
    }

    private static string ReachedPayload(string value, IMistType source, IMistType target)
    {
        return UnionEntry.Decomposed(source, target, value)
            ?? (Definition(target) is ClassType or AbstractType && BodyEmitter.EnteringBase(source, target) is null ? value : WidenPayload(value, source, target));
    }

    private static UnionStorage.Entry? Reached(IMistType source, IReadOnlyList<UnionStorage.Entry> destination, bool cast)
    {
        var key = UnionTypeKey.Of(source, keepsRoutedSlots: true);
        if(destination.FirstOrDefault(entry => entry.Constituents.Any(member => UnionTypeKey.Of(member, keepsRoutedSlots: true) == key)) is { } exact)
        {
            return exact;
        }

        var covering = destination.Where(entry => entry.Constituents.Count == 1 && Reaches(source, entry.Member, cast)).ToList();
        return covering.Find(entry => covering.TrueForAll(other => ReferenceEquals(entry, other) || Reaches(entry.Member, other.Member, cast: false)))
            ?? (covering.TrueForAll(entry => Definition(entry.Member) is ClassType or AbstractType) ? covering.FirstOrDefault() : null);
    }

    private static bool Reaches(IMistType source, IMistType target, bool cast)
    {
        var from = ConversionClassifier.Normalized(source, interner: null);
        var to = ConversionClassifier.Normalized(target, interner: null);
        if(UnionTypeKey.Of(from, keepsRoutedSlots: true) == UnionTypeKey.Of(to, keepsRoutedSlots: true))
        {
            return true;
        }

        if(TypeIdentity.HasQualification(from) || TypeIdentity.HasQualification(to))
        {
            return false;
        }

        if(from is ITupleType elements && to is ITupleType slots)
        {
            return elements.ElementTypes.Count == slots.ElementTypes.Count && elements.ElementTypes.Zip(slots.ElementTypes).All(pair => Reaches(pair.First, pair.Second, cast: true));
        }

        if(OptionalUnion.InnerType(to) is { } present)
        {
            return Reaches(OptionalUnion.InnerType(from) ?? from, present, cast: true);
        }

        if(to is UnionType union)
        {
            return from is not UnionType && UnionEntry.Arm(from, union) is { Constituent: var entered } && Reaches(from, entered, cast: true);
        }

        return ConversionRelation.IsWithinAsItself(from, to)
            && !(Definition(from) is ConcreteType { IsIntrinsic: true } && Definition(to) is AbstractType held
                && (cast || held.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName));
    }

    private static IMistType Definition(IMistType type)
    {
        var normalized = ConversionClassifier.Normalized(type, interner: null);
        return normalized is ConstructedType constructed ? constructed.Definition : normalized;
    }
}