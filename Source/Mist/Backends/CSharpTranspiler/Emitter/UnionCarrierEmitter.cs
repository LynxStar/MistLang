using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnionCarrierEmitter
{
    public static void Emit(
        string name, UnionType union, IReadOnlyDictionary<string, UnionType> carriers, CSharpWriter writer)
    {
        Emit(new UnionCarriers.Carrier(name, union, Site: null),
            carriers.Select(entry => new UnionCarriers.Carrier(entry.Key, entry.Value, Site: null)), writer);
    }

    public static void Emit(
        UnionCarriers.Carrier carrier, IEnumerable<UnionCarriers.Carrier> carriers, CSharpWriter writer)
    {
        var (_, union, site) = carrier;
        using var opening = TypeNameEmitter.Opening(carrier.Confined);
        var name = carrier.Own();
        var inline = StoredLocations.StoresInline(union);
        var modifier = inline ? "" : "readonly ";
        var entries = UnionStorage.Members(union);
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");

        if(ClosingWitnesses.Mark(union) is { } mark)
        {
            writer.WriteLine(mark);
        }

        var access = CarrierVisibility.Spell(carrier.Access(), site?.AssemblyAccess == true, site?.Owner, union, site?.IsAssemblyOnly == true);
        var described = ClosingWitnesses.Describe(carrier.Name);
        var contracts = new[] { HeldUnions.Used ? HeldUnions.Contract : null, described?.Contract }.OfType<string>().ToList();
        writer.WriteLine($"{access}{modifier}struct {name}{(contracts.Count > 0 ? $" : {string.Join(", ", contracts)}" : "")}{ConfinedParts.Constraints(carrier.Confined)}");

        using(writer.Block())
        {
            EmitStorage(carrier.Name, union, inline, writer);

            if(described is { } answer)
            {
                writer.WriteBlankLine();
                foreach(var member in answer.Members)
                {
                    writer.WriteLine(member);
                }
            }

            if(union.Constituents.Any(StoredLocations.InCarrier))
            {
                writer.WriteBlankLine();
                writer.WriteLine($"internal static {name} {UnionCarrierNames.SharedEntry}(byte tag, object value) => new {name}(tag, value);");
            }

            if(UnionCarrierNames.DefaultCarrierName(union) is var displayName && (site is not null || displayName != name))
            {
                writer.WriteBlankLine();
                writer.WriteLine($"public override string ToString() => \"{displayName}\";");
            }

            BorrowedCarrier.EmitUnion(name, union, writer);
            UnionDropEmitter.Emit(union, writer);

            if(CloneDemand.CopiesGenericSlots && CloneDemand.Clones is { } clones && DerivedCloneEmitter.CanCopy(union, clones))
            {
                var counter = 0;
                writer.WriteBlankLine();
                writer.WriteLine($"public {name} Clone() => {DerivedCloneEmitter.Copy("this", union, clones, ref counter) ?? "this"};");
            }

            foreach(var entry in entries)
            {
                EmitAccessors(carrier, entry.Member, entry.Tag, inline, writer);

                var respelled = entry.Constituents.Where(member => UnionStorage.SpellingIndex(union, member) > 0)
                    .Select(member => UnionCarrierNames.TestAccessor(member, union)).Distinct(StringComparer.Ordinal);
                foreach(var accessor in respelled)
                {
                    var type = Optional(entry.Member, TypeNameEmitter.EmitErased(entry.Member));
                    writer.WriteBlankLine();
                    writer.WriteLine($"public {type} {accessor} => {UnionCarrierNames.TestAccessor(entry.Member, union)};");
                }
            }

            foreach(var closing in HeldUnions.SplitsClosings ? carriers : [])
            {
                EmitClosingAccessors(carrier, closing, writer);
            }

            foreach(var entry in entries)
            {
                EmitEntry(name, union, entry.Member, entry.Tag, writer);
            }

            if(HeldUnions.Enters)
            {
                writer.WriteBlankLine();
                writer.WriteLine($"object {HeldUnions.Contract}.Enter(object value)");
                writer.WriteLine($"    => {string.Concat(entries.Select(entry => EnteringArm(carrier, entry)))}value;");
            }

            // A union widens into any union holding every constituent of it, as the binder already
            // admits; the carrier is where C# can be told so once, rather than at each use site.
            foreach(var source in carriers)
            {
                if(source.Name == carrier.Name || Widening(source, carrier) is not var (narrow, wide, arms, reaches)
                    || (reaches && !Declares(carrier, source)))
                {
                    continue;
                }

                var narrowName = source.Reference();
                writer.WriteBlankLine();
                writer.WriteLine($"public static implicit operator {name}({narrowName} value)");
                writer.WriteLine($"    => {Joined(arms, "value")};");

                if(narrow.Constituents.Count == wide.Constituents.Count - 1
                    && OptionalUnion.ContainsVoid(wide) && !OptionalUnion.ContainsVoid(narrow))
                {
                    EmitWithoutVoid(wide, Entries(carrier, wide), narrow, Entries(source, narrow), narrowName, writer);
                }
            }

            EmitReachedFrom(carrier, carriers, writer);
        }
    }

    /// <summary>
    /// C# takes <c>dynamic</c> in neither a conversion operator nor a pattern, so no program can name the carrier of a
    /// union whose constituent is spelled so and entered or tested by its type. A closing <see cref="UnknownClosings"/>
    /// answers for is entered by a factory and tested by asking the object.
    /// </summary>
    public static bool IsDeclarable(UnionType union)
    {
        return !union.Constituents.Any(constituent => TypeNameEmitter.EmitErased(constituent) == TypeNameEmitter.Dynamic
            && UnknownClosings.Of(constituent) is null
            && (!UnionEntry.NeedsFactory(union, constituent) || TestsPayload(union, constituent)));
    }

    private static void EmitStorage(string name, UnionType union, bool inline, CSharpWriter writer)
    {
        writer.WriteLine("private readonly byte _tag;");
        var slots = UnionStorage.Members(union).Where(slot => inline && StoredLocations.InCarrier(slot.Member)).ToList();
        if(inline)
        {
            writer.WriteLine("private readonly object _other;");
            foreach(var (type, tag, _) in slots)
            {
                writer.WriteLine($"private {TypeNameEmitter.EmitErased(type)} _slot{tag};");
            }

            var cases = string.Join(", ", slots.Select(slot => $"{slot.Tag} => _slot{slot.Tag}"));
            writer.WriteLine($"private object _value => _tag switch {{ {cases}, _ => _other }};");
        }
        else if(union.Constituents.Any(StoredLocations.InCarrier))
        {
            LifetimeLowering.RequireRuntime();
            writer.WriteLine("private readonly object storage;");
            var ownership = TypeNames.Of("MistOwnership");
            var lenders = UnionStorage.Members(union).Where(entry => StoredLocations.InCarrier(entry.Member))
                .Select(entry => $"{entry.Tag} when storage is {ownership}.LoanLocation<{TypeNameEmitter.EmitErased(entry.Member)}> location{entry.Tag} => location{entry.Tag}()");
            writer.WriteLine($"private object _value => _tag switch {{ {string.Join(", ", lenders)}, _ => storage }};");
        }
        else
        {
            writer.WriteLine("private readonly object _value;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public object Payload => _value;");
        if(union.Constituents.Any(StoredLocations.InCarrier))
        {
            writer.WriteLine($"internal object SharedPayload => {(inline ? "_value" : "storage")};");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"private {name}(byte tag, object value)");

        using(writer.Block())
        {
            writer.WriteLine("_tag = tag;");
            if(inline)
            {
                var tags = string.Join(" or ", slots.Select(slot => slot.Tag));
                writer.WriteLine($"_other = tag is {tags} ? null! : value;");
                foreach(var (type, tag, _) in slots)
                {
                    writer.WriteLine($"_slot{tag} = tag == {tag} ? ({TypeNameEmitter.EmitErased(type)})value : default;");
                }
            }
            else
            {
                writer.WriteLine(union.Constituents.Any(StoredLocations.InCarrier) ? "storage = value;" : "_value = value;");
            }
        }
    }

    private static void EmitWithoutVoid(
        UnionType wide, IReadOnlyList<UnionStorage.Entry> wideEntries, UnionType narrow, IReadOnlyList<UnionStorage.Entry> narrowEntries, string name, CSharpWriter writer)
    {
        var present = wide.Constituents.Where(part => !OptionalUnion.IsVoid(part))
            .Select(part => UnionTypeKey.Of(part, keepsRoutedSlots: true)).ToHashSet(StringComparer.Ordinal);
        if(!present.SetEquals(narrow.Constituents.Select(part => UnionTypeKey.Of(part, keepsRoutedSlots: true))))
        {
            return;
        }

        writer.WriteBlankLine();
        writer.WriteLine($"internal {name} WithoutVoid()");
        using(writer.Block())
        {
            writer.WriteLine("switch (_tag)");
            using var cases = writer.Block();
            foreach(var destination in narrowEntries)
            {
                var source = Held(destination, wideEntries)!;
                writer.WriteLine($"case {source.Tag}: return {Reentered(source, wide, destination, narrow, name)};");
            }

            writer.WriteLine($"default: throw new {TypeNames.Of("System.InvalidOperationException")}(\"Union holds no present value\");");
        }
    }

    private static UnionStorage.Entry? Held(UnionStorage.Entry destination, IReadOnlyList<UnionStorage.Entry> entries)
    {
        var key = UnionTypeKey.Of(destination.Member);
        return entries.FirstOrDefault(entry => UnionTypeKey.Of(entry.Member) == key);
    }

    private static string Reentered(UnionStorage.Entry source, UnionType wide, UnionStorage.Entry destination, UnionType narrow, string name)
    {
        var part = destination.Member;
        var held = $"As{UnionCarrierNames.ConstituentName(source.Member, wide)}";
        return StoredLocations.InCarrier(part) ? $"{name}.{UnionCarrierNames.SharedEntry}({destination.Tag}, SharedPayload)"
            : UnionEntry.NeedsFactory(narrow, part) ? $"{name}.{UnionCarrierNames.EntryFactory(part, narrow)}({held})"
            : $"({name}){held}";
    }

    /// <summary>
    /// A union closing T flattens into the carrier of <c>T | bool</c>, which has an entry for each of its constituents and
    /// none for the whole, so a test of T reads the closing's own carrier rebuilt from whichever of them is held.
    /// </summary>
    private static void EmitClosingAccessors(UnionCarriers.Carrier carrier, UnionCarriers.Carrier closing, CSharpWriter writer)
    {
        var name = closing.Reference();
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach(var (wide, narrow) in carrier.Spelled.SelectMany(wide => closing.Spelled.Select(narrow => (wide, narrow))))
        {
            var entries = Entries(carrier, wide);
            var held = Entries(closing, narrow).Select(part => (Part: part, Source: Held(part, entries))).ToList();
            var accessor = UnionCarrierNames.NarrowingAccessor(narrow, wide);
            if(held.Exists(pair => pair.Source is null) || !emitted.Add(accessor))
            {
                continue;
            }

            var arms = held.Select(pair => $"_tag == {pair.Source!.Tag} ? {Reentered(pair.Source, wide, pair.Part, narrow, name)} : ");
            writer.WriteBlankLine();
            writer.WriteLine($"internal {name}? {accessor}");
            writer.WriteLine($"    => {string.Concat(arms)}({name}?)null;");
        }
    }

    private static void EmitAccessors(UnionCarriers.Carrier carrier, IMistType constituent, int tag, bool inline, CSharpWriter writer)
    {
        var union = carrier.Union;
        var constituentName = UnionCarrierNames.ConstituentName(constituent, union);
        var typeName = TypeNameEmitter.EmitErased(constituent);
        var located = StoredLocations.InCarrier(constituent);
        var read = inline && located ? $"_slot{tag}" : $"({typeName})_value";

        writer.WriteBlankLine();
        writer.WriteLine($"public bool {UnionCarrierNames.TagTest(constituent, union)} => _tag == {tag};");
        writer.WriteBlankLine();
        writer.WriteLine($"public {typeName} As{constituentName} => _tag == {tag}");
        writer.WriteLine($"    ? {read}");
        writer.WriteLine(
            $"    : throw new {TypeNames.Of("System.InvalidOperationException")}(\"Union does not hold {constituentName}\");");
        writer.WriteBlankLine();
        writer.WriteLine(
            $"public {Optional(constituent, typeName)} "
            + $"{UnionCarrierNames.NarrowingAccessor(constituent, union)} "
            + $"=> {NarrowingValue(carrier, constituent, tag)};");

        var siblings = UnionStorage.SiblingClosings(union, constituent);
        var admitted = siblings.Count > 0 ? siblings : UnionStorage.AdmittedPurityVariants(union, constituent);
        if(admitted.Count > 0)
        {
            var tags = string.Join(" or ", admitted.Select(entry => entry.Tag).Prepend(tag));
            var payload = siblings.Count > 0 ? $"_value as {typeName}" : $"({typeName})_value";
            writer.WriteBlankLine();
            writer.WriteLine(
                $"public {Optional(constituent, typeName)} {UnionCarrierNames.TestAccessor(constituent, union)} "
                + $"=> _tag is {tags} ? {ReadForPattern(constituent, payload)} : {Absent(constituent)};");
        }

        if(located)
        {
            writer.WriteBlankLine();
            if(inline)
            {
                writer.WriteLine($"[{TypeNames.Attribute("System.Diagnostics.CodeAnalysis.UnscopedRef")}]");
            }

            writer.WriteLine($"public ref {typeName} {UnionCarrierNames.StoredAccessor(constituent, union)}");
            using(writer.Block())
            {
                writer.WriteLine("get");
                using(writer.Block())
                {
                    var unavailable = TestsPayload(union, constituent)
                        ? $"_value is not {PayloadPattern(carrier, constituent, tag)}"
                        : $"_tag != {tag}";
                    writer.WriteLine($"if ({unavailable})");
                    using(writer.Block())
                    {
                        writer.WriteLine($"throw new {TypeNames.Of("System.InvalidOperationException")}(\"Union does not hold {constituentName}\");");
                    }

                    if(inline)
                    {
                        writer.WriteLine($"return ref _slot{tag};");
                    }
                    else
                    {
                        writer.WriteLine($"if (storage is {TypeNames.Of("MistOwnership")}.LoanLocation<{typeName}> lender) return ref lender();");
                        writer.WriteLine($"return ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.Unbox<{typeName}>(storage);");
                    }
                }
            }
        }
    }

    internal static string NarrowingValue(UnionType union, IMistType constituent, int tag)
    {
        return NarrowingValue(new UnionCarriers.Carrier("", union, Site: null), constituent, tag);
    }

    private static string NarrowingValue(UnionCarriers.Carrier carrier, IMistType constituent, int tag)
    {
        var payload = $"({TypeNameEmitter.EmitErased(constituent)})_value";
        var absent = Absent(constituent);
        if(UnknownClosings.Of(constituent) is { } unknown)
        {
            return $"{UnknownClosings.Test(unknown, "_value")} ? {payload} : {absent}";
        }

        return TestsPayload(carrier.Union, constituent)
            ? $"_value is {PayloadPattern(carrier, constituent, tag)} matched ? {ReadForPattern(constituent, "matched")} : {absent}"
            : $"_tag == {tag} ? {ReadForPattern(constituent, payload)} : {absent}";
    }

    /// <summary>
    /// A bare <c>null</c> beside a struct payload types the conditional as the struct, which C# then reaches
    /// through any user-defined conversion from a reference type -- Standard's Error converts from
    /// System.Exception -- so an absent struct is spelled as its nullable.
    /// </summary>
    private static string Absent(IMistType constituent)
    {
        return TypeNameEmitter.IsValueKind(constituent) && !OptionalUnion.IsVoid(constituent)
            ? $"({TypeNameEmitter.EmitErased(constituent)}?)null"
            : "null";
    }

    private static string ReadForPattern(IMistType constituent, string payload)
    {
        return SlotBases.Answered(constituent) is { } based && SlotBases.IsCopied(based)
            ? $"({payload})?.{SlotBases.Copy}"
            : payload;
    }

    private static string PayloadPattern(UnionCarriers.Carrier carrier, IMistType constituent, int tag)
    {
        using var erased = TypeNameEmitter.Erasing();
        var spelled = TypeNameEmitter.EmitAsPatternType(constituent);
        var members = UnionStorage.Shared(carrier.Union, constituent) ? [] : ErasedShape.Members(constituent);
        if(members.Count > 0 && carrier.Spelled.Count > 1)
        {
            // Unions that differ only in a carried slot share the carrier, so it checks what all of them ask and the test compares the rest.
            members = [.. carrier.Spelled.SelectMany(union => Entries(carrier, union)).Where(entry => entry.Tag == tag)
                .SelectMany(entry => entry.Constituents).Select(ErasedShape.Members).Aggregate(members, (common, asked) => [.. common.Intersect(asked, StringComparer.Ordinal)])];
        }

        return members.Count == 0 ? spelled : $"{spelled} {ErasedShape.Clause(members)}";
    }

    internal static bool AnswersForEveryEntry(UnionType union, IMistType constituent)
    {
        return UnionCarrierNames.TestAccessor(constituent, union) == UnionCarrierNames.NarrowingAccessor(constituent, union)
            && TestsPayload(union, constituent);
    }

    private static bool TestsPayload(UnionType union, IMistType constituent)
    {
        if(Requirement.Unrefined(TypeNameEmitter.Closed(constituent)) is IFunctionType { IsPure: true }
            || ErasedShape.UnstatedElements(constituent) is not null)
        {
            return false;
        }

        if(!UnionEntry.SharesSpelling(union, constituent, ignoreRefinements: true))
        {
            return true;
        }

        using var unannotated = TypeNameEmitter.Oblivious();
        var spelling = TypeNameEmitter.EmitErased(constituent);
        return union.Constituents.Any(other => ErasedShape.Members(other).Count > 0 && TypeNameEmitter.Emit(other) == spelling);
    }

    /// <summary>
    /// Standard declares ValueTask a class so it can carry a discipline, but the CLR type is a struct, so its absence is
    /// spelled as a nullable value even where reference annotations are off.
    /// </summary>
    private static string Optional(IMistType constituent, string typeName)
    {
        return TaskResult.IsValueTask(TypeNameEmitter.Closed(constituent)) ? $"{typeName}?" : TypeNameEmitter.EmitOptionalErased(constituent);
    }

    private static void EmitEntry(string name, UnionType union, IMistType constituent, int tag, CSharpWriter writer)
    {
        var typeName = TypeNameEmitter.EmitErased(constituent);

        writer.WriteBlankLine();
        writer.WriteLine(UnionEntry.NeedsFactory(union, constituent)
            ? $"public static {name} {UnionCarrierNames.EntryFactory(constituent, union)}({typeName} value)"
            : $"public static implicit operator {name}({typeName} value)");
        writer.WriteLine($"    => new {name}({tag}, value);");
    }

    private static string EnteringArm(UnionCarriers.Carrier carrier, UnionStorage.Entry entry)
    {
        var test = UnknownClosings.Of(entry.Member) is { } unknown ? UnknownClosings.Test(unknown, "value")
            : TestsPayload(carrier.Union, entry.Member) ? $"value is {PayloadPattern(carrier, entry.Member, entry.Tag)}" : null;
        return test is null ? "" : $"{test} ? new {carrier.Name}({entry.Tag}, ({TypeNameEmitter.EmitErased(entry.Member)})value) : ";
    }

    private static List<WideningArm>? WideningArms(
        string name, UnionType narrow, UnionType wide, IReadOnlyList<UnionStorage.Entry> destination)
    {
        var source = UnionStorage.Members(narrow);
        var sharesEntry = source.Count < narrow.Constituents.Count || destination.Count < wide.Constituents.Count;
        var grows = narrow.Constituents.Count < wide.Constituents.Count;

        var arms = new List<WideningArm>(source.Count);
        foreach(var entry in source)
        {
            var constituentName = UnionCarrierNames.ConstituentName(entry.Member, narrow);
            var payload = $"value.As{constituentName}";
            if(WidenEntry(name, entry, destination, sharesEntry, grows, StoredLocations.StoresInline(wide), payload) is not { } rewrapped)
            {
                return null;
            }

            arms.Add(new WideningArm(constituentName, rewrapped));
        }

        return arms;
    }

    private static string? WidenEntry(
        string name, UnionStorage.Entry source, IReadOnlyList<UnionStorage.Entry> destination, bool sharesEntry, bool grows, bool inline, string value)
    {
        var destinations = source.Constituents.Select(member => (Member: member, Destination: Destination(member, destination, sharesEntry, grows))).ToList();
        if(destinations.Any(choice => choice.Destination.Entry is null))
        {
            return null;
        }

        var groups = destinations.OrderByDescending(choice => choice.Destination.Exact).GroupBy(choice => choice.Destination.Entry!).ToList();
        var arms = new List<string>(groups.Count);
        foreach(var group in groups)
        {
            var payload = StoredLocations.InCarrier(source.Member) && BodyEmitter.SameLocationType(source.Member, group.Key.Member)
                ? (inline ? "value.Payload" : "value.SharedPayload") : WidenPayload(value, group.First().Member, group.Key.Member);
            var rewrapped = $"new {name}({group.Key.Tag}, {payload})";
            if(ReferenceEquals(group, groups[^1]))
            {
                arms.Add(rewrapped);
                break;
            }

            var tests = group.Select(choice => BodyEmitter.SharedEntryComparisons(choice.Member, value)).ToList();
            if(tests.Any(test => test.Count == 0))
            {
                return null;
            }

            var matched = string.Join(" || ", tests.Select(test => $"({string.Join(" && ", test)})"));
            arms.Add($"{matched} ? {rewrapped}");
        }

        return string.Join(" : ", arms);
    }

    private static (UnionStorage.Entry? Entry, bool Exact) Destination(
        IMistType source, IReadOnlyList<UnionStorage.Entry> destination, bool sharesEntry, bool grows)
    {
        var key = UnionTypeKey.Of(source, keepsRoutedSlots: true);
        var exact = destination.FirstOrDefault(entry =>
            entry.Constituents.Any(member => UnionTypeKey.Of(member, keepsRoutedSlots: true) == key));
        if(exact is not null)
        {
            return (exact, true);
        }

        var covered = destination.Where(entry => entry.Constituents.Any(target =>
            sharesEntry ? Covers(source, target) : UnionStorage.CanForgetPurity(source, target))).ToList();
        if(UnionEntry.Sole(source, covered, entry => entry.Member) is { } unique)
        {
            return (unique, false);
        }

        // A source carrier can serve several Mist unions that agree on layout, so its representative may name a different closing.
        var storage = UnionTypeKey.Of(source);
        var shared = sharesEntry && grows ? destination.FirstOrDefault(entry => entry.Constituents.Count > 1 && UnionTypeKey.Of(entry.Member) == storage) : null;
        return (shared, false);
    }

    private static bool Covers(IMistType member, IMistType target)
    {
        var from = ConversionClassifier.Normalized(member, interner: null);
        var to = ConversionClassifier.Normalized(target, interner: null);
        return ConversionRelation.IsWithinAsItself(from, to) || ConversionClassifier.AgreesUpToUnknownValues(from, to);
    }

    private static string WidenPayload(string value, IMistType source, IMistType target)
    {
        var spelled = TypeNameEmitter.EmitErased(target);
        if(TypeNameEmitter.EmitErased(source) == spelled)
        {
            return value;
        }

        using var erasing = TypeNameEmitter.Erasing();
        return BodyEmitter.EnteringBase(source, target) is var (opening, closing)
            ? $"{opening}{value}{closing}"
            : $"({spelled}){value}";
    }
}