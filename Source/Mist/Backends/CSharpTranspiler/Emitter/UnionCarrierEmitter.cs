using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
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
                if(narrowName == name || !IsNarrower(narrow, union))
                {
                    continue;
                }

                var source = UnionStorage.Members(narrow);
                var arms = source.Select(entry =>
                {
                    var constituentName = UnionCarrierNames.ConstituentName(entry.Member, narrow);
                    var rewrapped = $"new {name}({TagOf(union, entry.Member)}, value.As{constituentName})";
                    return entry.Tag == source.Count ? rewrapped : $"value.Is{constituentName} ? {rewrapped}";
                });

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

        var admitted = UnionStorage.AdmittedPurityVariants(union, constituent);
        if(admitted.Count > 0)
        {
            var tags = string.Join(" or ", admitted.Select(entry => entry.Tag).Prepend(tag));
            writer.WriteBlankLine();
            writer.WriteLine(
                $"public {Optional(constituent, typeName)} {UnionCarrierNames.TestAccessor(constituent, union)} "
                + $"=> _tag is {tags} ? ({typeName})_value : null;");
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

    private static bool IsNarrower(UnionType narrow, UnionType wide)
    {
        return narrow.Constituents.Count < wide.Constituents.Count
            && narrow.Constituents.All(constituent => TagOf(wide, constituent) > 0);
    }

    private static int TagOf(UnionType union, IMistType constituent)
    {
        var key = UnionTypeKey.Of(constituent, keepsRoutedSlots: true);
        var entries = UnionStorage.Members(union);
        var exact = entries.FirstOrDefault(entry =>
            entry.Constituents.Any(member => UnionTypeKey.Of(member, keepsRoutedSlots: true) == key));
        if(exact is not null)
        {
            return exact.Tag;
        }

        // A source carrier can serve several Mist unions that agree on layout, so its representative may name a different closing.
        var storage = UnionTypeKey.Of(constituent);
        return entries.FirstOrDefault(entry => entry.Constituents.Count > 1 && UnionTypeKey.Of(entry.Member) == storage)?.Tag ?? 0;
    }
}