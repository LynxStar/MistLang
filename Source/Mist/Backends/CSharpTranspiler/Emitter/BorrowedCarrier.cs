using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class BorrowedCarrier
{
    [field: ThreadStatic]
    public static bool UsesOptional { get; set; }

    public static bool PassesLoan(Parameter parameter, Method? method)
    {
        return method is not (null or Operator or CastOperator or { Modifiers.IsClrProjected: true } or { Modifiers.IsIntrinsic: true })
            && (ArgumentKeywords.BorrowsByRef(parameter, method) || (IsReadonly(parameter) && !AsyncPromotion.EmitsAsync(method)))
            && Requirement.Unrefined(parameter.Type) is UnionType union
            && union.Constituents.Any(StoredLocations.InCarrier);
    }

    public static bool IsReadonly(Parameter parameter)
    {
        return parameter.Modifier.Direction == ByRefDirection.In;
    }

    public static string Type(IMistType type, bool readOnly)
    {
        if(OptionalUnion.InnerType(Requirement.Unrefined(TypeNameEmitter.Closed(type))) is { } payload)
        {
            UsesOptional = true;
            return $"{TypeNames.Of(OptionalName(readOnly))}<{TypeNameEmitter.EmitInferable(payload)}>";
        }

        return $"{TypeNameEmitter.EmitInferable(type)}.{UnionName(readOnly)}";
    }

    private static string OptionalName(bool readOnly)
    {
        return readOnly ? "MistOptionalReadOnlyLoan" : "MistOptionalLoan";
    }

    private static string UnionName(bool readOnly)
    {
        return readOnly ? "ReadOnlyBorrow" : "Borrow";
    }

    public static string? Member(IMistType type, IMistType payload)
    {
        if(Requirement.Unrefined(TypeNameEmitter.Closed(type)) is not UnionType union)
        {
            return null;
        }

        if(OptionalUnion.InnerType(union) is { } inner)
        {
            return BodyEmitter.SameLocationType(inner, payload) ? "Member" : null;
        }

        var entries = UnionStorage.Members(union).Where(entry => StoredLocations.InCarrier(entry.Member)
            && BodyEmitter.SameLocationType(entry.Member, payload)).ToArray();
        return entries is [var entry] ? UnionCarrierNames.StoredAccessor(entry.Member, union) : null;
    }

    public static IEnumerable<IMistType> WidenedMembers(IMistType source, IMistType target)
    {
        return Requirement.Unrefined(TypeNameEmitter.Closed(source)) is UnionType union && !OptionalUnion.IsOptional(union)
            ? UnionStorage.Members(union).Select(entry => entry.Member)
                .Where(member => StoredLocations.InCarrier(member) && Member(target, member) is not null)
            : [];
    }

    public static void EmitOptional(CSharpWriter writer)
    {
        EmitOptional(writer, readOnly: false);
        writer.WriteBlankLine();
        EmitOptional(writer, readOnly: true);
    }

    private static void EmitOptional(CSharpWriter writer, bool readOnly)
    {
        var name = OptionalName(readOnly);
        var storage = readOnly ? "ref readonly" : "ref";
        var parameter = readOnly ? "in" : "ref";
        writer.WriteLine($"public readonly ref struct {name}<T> where T : struct");
        using(writer.Block())
        {
            writer.WriteLine($"private readonly {storage} T? native;");
            writer.WriteLine($"private readonly {storage} T member;");
            writer.WriteLine("private readonly bool adapted;");
            writer.WriteBlankLine();
            writer.WriteLine($"public {name}({parameter} T? native) {{ this.native = ref native; }}");
            writer.WriteLine($"public {name}({parameter} T member) {{ this.member = ref member; adapted = true; }}");
            writer.WriteBlankLine();
            if(!readOnly)
            {
                var view = $"{OptionalName(readOnly: true)}<T>";
                writer.WriteLine($"public static implicit operator {view}({name}<T> loan) => loan.adapted ? new {view}(in loan.member) : new {view}(in loan.native);");
                writer.WriteLine("public ref T? Native => ref native;");
            }

            writer.WriteLine("public T? Value => adapted ? member : native;");
            writer.WriteLine("public ref readonly T? ReadonlyNative => ref (adapted ? ref (new T?[] { member })[0] : ref native);");
            var payload = NullableLocations.Value("native", readOnly);
            writer.WriteLine($"public {storage} T Member => ref (adapted ? ref member : ref {payload});");
        }
    }

    public static void EmitUnion(string name, UnionType union, CSharpWriter writer)
    {
        var entries = UnionStorage.Members(union).Where(entry => StoredLocations.InCarrier(entry.Member)).ToArray();
        if(entries.Length == 0)
        {
            return;
        }

        // A loan keeps either the carrier's address or the member's address so every payload write reaches its lender immediately.
        EmitUnionLoan(name, union, entries, writer, readOnly: false);
        EmitUnionLoan(name, union, entries, writer, readOnly: true);
    }

    private static void EmitUnionLoan(string name, UnionType union, UnionStorage.Entry[] entries, CSharpWriter writer, bool readOnly)
    {
        var loan = UnionName(readOnly);
        var storage = readOnly ? "ref readonly" : "ref";
        var parameter = readOnly ? "in" : "ref";
        var native = readOnly && StoredLocations.StoresInline(union)
            ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in native)" : "native";
        writer.WriteBlankLine();
        writer.WriteLine($"public readonly ref struct {loan}");
        using(writer.Block())
        {
            writer.WriteLine($"private readonly {storage} {name} native;");
            writer.WriteLine("private readonly byte tag;");
            foreach(var entry in entries)
            {
                writer.WriteLine($"private readonly {storage} {TypeNameEmitter.EmitErased(entry.Member)} member{entry.Tag};");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public {loan}({parameter} {name} native) {{ this.native = ref native; }}");
            var adapted = new List<int>();
            foreach(var entry in entries)
            {
                var type = TypeNameEmitter.EmitErased(entry.Member);
                var accessor = UnionCarrierNames.StoredAccessor(entry.Member, union);
                if(Member(union, entry.Member) == accessor)
                {
                    writer.WriteLine($"public {loan}({parameter} {type} member) {{ member{entry.Tag} = ref member; tag = {entry.Tag}; }}");
                    adapted.Add(entry.Tag);
                }

                writer.WriteLine($"public {storage} {type} {accessor} => ref (tag == {entry.Tag} ? ref member{entry.Tag} : ref {native}.{accessor});");
            }

            writer.WriteBlankLine();
            if(!readOnly)
            {
                var view = UnionName(readOnly: true);
                writer.WriteLine($"public static implicit operator {view}({loan} loan) => loan.tag switch");
                writer.WriteLine("{");
                writer.Indent();
                foreach(var tag in adapted)
                {
                    writer.WriteLine($"{tag} => new {view}(in loan.member{tag}),");
                }

                writer.WriteLine($"_ => new {view}(in loan.native),");
                writer.Dedent();
                writer.WriteLine("};");
                writer.WriteLine($"public ref {name} Native => ref native;");
            }

            writer.WriteLine($"public ref readonly {name} ReadonlyNative => ref (tag == 0 ? ref native : ref (new {name}[] {{ Value }})[0]);");
            writer.WriteLine($"public {name} Value => tag switch");
            writer.WriteLine("{");
            writer.Indent();
            foreach(var entry in entries)
            {
                writer.WriteLine($"{entry.Tag} => new {name}({entry.Tag}, member{entry.Tag}),");
            }

            writer.WriteLine("_ => native,");
            writer.Dedent();
            writer.WriteLine("};");
        }
    }
}