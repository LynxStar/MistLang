using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class UnionCarrierEmitter
{
    public static void Emit(
        string name, UnionType union, IReadOnlyDictionary<string, UnionType> carriers, CSharpWriter writer)
    {
        var entries = UnionStorage.Members(union);
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine($"{(CarrierVisibility.IsPublic(union) ? "public" : "internal")} readonly struct {name}");

        using(writer.Block())
        {
            writer.WriteLine("private readonly byte _tag;");
            writer.WriteLine("private readonly object _value;");
            writer.WriteBlankLine();
            writer.WriteLine("public object Payload => _value;");
            writer.WriteBlankLine();
            writer.WriteLine($"private {name}(byte tag, object value)");

            using(writer.Block())
            {
                writer.WriteLine("_tag = tag;");
                writer.WriteLine("_value = value;");
            }

            if(UnionCarrierNames.DefaultCarrierName(union) is var displayName && displayName != name)
            {
                writer.WriteBlankLine();
                writer.WriteLine($"public override string ToString() => \"{displayName}\";");
            }

            ResultDropEmitter.Emit(union, writer);
            UnionDropEmitter.Emit(union, writer);

            if(CloneDemand.CopiesGenericSlots && CloneDemand.Clones is { } clones && DerivedCloneEmitter.CanCopy(union, clones))
            {
                var counter = 0;
                writer.WriteBlankLine();
                writer.WriteLine($"public {name} Clone() => {DerivedCloneEmitter.Copy("this", union, clones, ref counter) ?? "this"};");
            }

            foreach(var entry in entries)
            {
                EmitAccessors(union, entry.Member, entry.Tag, writer);
            }

            foreach(var entry in entries)
            {
                EmitEntry(name, union, entry.Member, entry.Tag, writer);
            }

            // A union widens into any union holding every constituent of it, as the binder already
            // admits; the carrier is where C# can be told so once, rather than at each use site.
            foreach(var (narrowName, narrow) in carriers)
            {
                if(narrowName == name || WideningArms(name, narrow, union, entries) is not { } arms)
                {
                    continue;
                }

                writer.WriteBlankLine();
                writer.WriteLine($"public static implicit operator {name}({narrowName} value)");
                writer.WriteLine($"    => {string.Join(" : ", arms)};");
            }
        }
    }

    private static void EmitAccessors(UnionType union, IMistType constituent, int tag, CSharpWriter writer)
    {
        var constituentName = UnionCarrierNames.ConstituentName(constituent, union);
        var typeName = TypeNameEmitter.EmitErased(constituent);

        writer.WriteBlankLine();
        writer.WriteLine($"public bool Is{constituentName} => _tag == {tag};");
        writer.WriteBlankLine();
        writer.WriteLine($"public {typeName} As{constituentName} => _tag == {tag}");
        writer.WriteLine($"    ? ({typeName})_value");
        writer.WriteLine(
            $"    : throw new System.InvalidOperationException(\"Union does not hold {constituentName}\");");
        writer.WriteBlankLine();
        writer.WriteLine(
            $"public {Optional(constituent, typeName)} "
            + $"{UnionCarrierNames.NarrowingAccessor(constituent, union)} "
            + $"=> _tag == {tag} ? ({typeName})_value : null;");

        var siblings = UnionStorage.SiblingClosings(union, constituent);
        var admitted = siblings.Count > 0 ? siblings : UnionStorage.AdmittedPurityVariants(union, constituent);
        if(admitted.Count > 0)
        {
            var tags = string.Join(" or ", admitted.Select(entry => entry.Tag).Prepend(tag));
            var payload = siblings.Count > 0 ? $"_value as {typeName}" : $"({typeName})_value";
            writer.WriteBlankLine();
            writer.WriteLine(
                $"public {Optional(constituent, typeName)} {UnionCarrierNames.TestAccessor(constituent, union)} "
                + $"=> _tag is {tags} ? {payload} : null;");
        }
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

    private static List<string>? WideningArms(
        string name, UnionType narrow, UnionType wide, IReadOnlyList<UnionStorage.Entry> destination)
    {
        var source = UnionStorage.Members(narrow);
        var sharesEntry = source.Count < narrow.Constituents.Count || destination.Count < wide.Constituents.Count;
        var grows = narrow.Constituents.Count < wide.Constituents.Count;

        var arms = new List<string>(source.Count);
        foreach(var entry in source)
        {
            var constituentName = UnionCarrierNames.ConstituentName(entry.Member, narrow);
            var payload = $"value.As{constituentName}";
            if(WidenEntry(name, entry, destination, sharesEntry, grows, payload) is not { } rewrapped)
            {
                return null;
            }

            arms.Add(entry.Tag == source.Count ? rewrapped : $"value.Is{constituentName} ? {rewrapped}");
        }

        return arms;
    }

    private static string? WidenEntry(
        string name, UnionStorage.Entry source, IReadOnlyList<UnionStorage.Entry> destination, bool sharesEntry, bool grows, string value)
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
            var payload = WidenPayload(value, group.First().Member, group.Key.Member);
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
        if(covered is [var unique])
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