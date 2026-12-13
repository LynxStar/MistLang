using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class UnionCarrierEmitter
{
    public static void Emit(
        string name, UnionType union, IReadOnlyDictionary<string, UnionType> carriers, CSharpWriter writer)
    {
        var inline = StoredLocations.StoresInline(union);
        var modifier = inline ? "" : "readonly ";
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"{(CarrierVisibility.IsPublic(union) ? "public" : "internal")} {modifier}struct {name}");

        using(writer.Block())
        {
            EmitStorage(name, union, inline, writer);

            if(union.Constituents.Any(StoredLocations.InCarrier))
            {
                writer.WriteBlankLine();
                writer.WriteLine($"internal static {name} {UnionCarrierNames.SharedEntry}(byte tag, object value) => new {name}(tag, value);");
            }

            ResultDropEmitter.Emit(union, writer);
            UnionDropEmitter.Emit(union, writer);

            if(CloneDemand.CopiesGenericSlots && CloneDemand.Clones is { } clones && DerivedCloneEmitter.CanCopy(union, clones))
            {
                var counter = 0;
                writer.WriteBlankLine();
                writer.WriteLine($"public {name} Clone() => {DerivedCloneEmitter.Copy("this", union, clones, ref counter) ?? "this"};");
            }

            for(var i = 0; i < union.Constituents.Count; i++)
            {
                EmitAccessors(union, union.Constituents[i], i + 1, inline, writer);
            }

            for(var i = 0; i < union.Constituents.Count; i++)
            {
                EmitEntry(name, union, union.Constituents[i], i + 1, writer);
            }

            // A union widens into any union holding every constituent of it, as the binder already
            // admits; the carrier is where C# can be told so once, rather than at each use site.
            foreach(var (narrowName, narrow) in carriers)
            {
                if(narrowName == name || !IsNarrower(narrow, union))
                {
                    continue;
                }

                var arms = narrow.Constituents.Select((constituent, i) =>
                {
                    var constituentName = UnionCarrierNames.ConstituentName(constituent, narrow);
                    var held = StoredLocations.InCarrier(constituent) ? "Payload" : $"As{constituentName}";
                    var rewrapped = $"new {name}({TagOf(union, constituent)}, value.{held})";
                    return i == narrow.Constituents.Count - 1 ? rewrapped : $"value.Is{constituentName} ? {rewrapped}";
                });

                writer.WriteBlankLine();
                writer.WriteLine($"public static implicit operator {name}({narrowName} value)");
                writer.WriteLine($"    => {string.Join(" : ", arms)};");

                if(narrow.Constituents.Count == union.Constituents.Count - 1
                    && OptionalUnion.ContainsVoid(union) && !OptionalUnion.ContainsVoid(narrow))
                {
                    EmitWithoutVoid(union, narrow, narrowName, writer);
                }
            }
        }
    }

    private static void EmitStorage(string name, UnionType union, bool inline, CSharpWriter writer)
    {
        writer.WriteLine("private readonly byte _tag;");
        var slots = union.Constituents.Select((type, index) => (Type: type, Tag: index + 1))
            .Where(slot => inline && StoredLocations.InCarrier(slot.Type)).ToList();
        if(inline)
        {
            writer.WriteLine("private readonly object _other;");
            foreach(var (type, tag) in slots)
            {
                writer.WriteLine($"private {TypeNameEmitter.Emit(type)} _slot{tag};");
            }

            var cases = string.Join(", ", slots.Select(slot => $"{slot.Tag} => _slot{slot.Tag}"));
            writer.WriteLine($"private object _value => _tag switch {{ {cases}, _ => _other }};");
        }
        else
        {
            writer.WriteLine("private readonly object _value;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public object Payload => _value;");
        writer.WriteBlankLine();
        writer.WriteLine($"private {name}(byte tag, object value)");

        using(writer.Block())
        {
            writer.WriteLine("_tag = tag;");
            if(inline)
            {
                var tags = string.Join(" or ", slots.Select(slot => slot.Tag));
                writer.WriteLine($"_other = tag is {tags} ? null! : value;");
                foreach(var (type, tag) in slots)
                {
                    writer.WriteLine($"_slot{tag} = tag == {tag} ? ({TypeNameEmitter.Emit(type)})value : default;");
                }
            }
            else
            {
                writer.WriteLine("_value = value;");
            }
        }
    }

    private static void EmitWithoutVoid(UnionType wide, UnionType narrow, string name, CSharpWriter writer)
    {
        writer.WriteBlankLine();
        writer.WriteLine($"internal {name} WithoutVoid()");
        using(writer.Block())
        {
            writer.WriteLine("switch (_tag)");
            using var cases = writer.Block();
            foreach(var part in narrow.Constituents)
            {
                var held = $"As{UnionCarrierNames.ConstituentName(part, wide)}";
                var entry = StoredLocations.InCarrier(part) ? $"{name}.{UnionCarrierNames.SharedEntry}({TagOf(narrow, part)}, _value)"
                    : UnionEntry.NeedsFactory(narrow, part) ? $"{name}.{UnionCarrierNames.EntryFactory(part, narrow)}({held})"
                    : $"({name}){held}";
                writer.WriteLine($"case {TagOf(wide, part)}: return {entry};");
            }

            writer.WriteLine($"default: throw new {TypeNames.Of("System.InvalidOperationException")}(\"Union holds no present value\");");
        }
    }

    private static void EmitAccessors(UnionType union, IMistType constituent, int tag, bool inline, CSharpWriter writer)
    {
        var constituentName = UnionCarrierNames.ConstituentName(constituent, union);
        var typeName = TypeNameEmitter.Emit(constituent);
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
            + $"=> {NarrowingValue(union, constituent, tag)};");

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
                        ? $"_value is not {ErasedShape.Tested(constituent)}"
                        : $"_tag != {tag}";
                    writer.WriteLine($"if ({unavailable})");
                    using(writer.Block())
                    {
                        writer.WriteLine($"throw new {TypeNames.Of("System.InvalidOperationException")}(\"Union does not hold {constituentName}\");");
                    }

                    writer.WriteLine(inline ? $"return ref _slot{tag};" : $"return ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.Unbox<{typeName}>(_value);");
                }
            }
        }
    }

    internal static string NarrowingValue(UnionType union, IMistType constituent, int tag)
    {
        return TestsPayload(union, constituent)
            ? $"_value is {ErasedShape.Tested(constituent)} matched ? matched : null"
            : $"_tag == {tag} ? ({TypeNameEmitter.Emit(constituent)})_value : null";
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
        var spelling = TypeNameEmitter.Emit(constituent);
        return union.Constituents.Any(other => ErasedShape.Members(other).Count > 0 && TypeNameEmitter.Emit(other) == spelling);
    }

    /// <summary>
    /// Standard declares ValueTask a class so it can carry a discipline, but the CLR type is a struct, so its absence is
    /// spelled as a nullable value even where reference annotations are off.
    /// </summary>
    private static string Optional(IMistType constituent, string typeName)
    {
        return TaskResult.IsValueTask(TypeNameEmitter.Closed(constituent)) ? $"{typeName}?" : TypeNameEmitter.EmitOptional(constituent);
    }

    private static void EmitEntry(string name, UnionType union, IMistType constituent, int tag, CSharpWriter writer)
    {
        var typeName = TypeNameEmitter.Emit(constituent);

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
        var name = UnionCarrierNames.ConstituentName(constituent, union);

        for(var i = 0; i < union.Constituents.Count; i++)
        {
            if(union.Constituents[i].FullyQualifiedName == constituent.FullyQualifiedName
                && UnionCarrierNames.ConstituentName(union.Constituents[i], union) == name)
            {
                return i + 1;
            }
        }

        return 0;
    }
}