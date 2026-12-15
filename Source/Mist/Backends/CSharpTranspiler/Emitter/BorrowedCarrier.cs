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
            && ArgumentKeywords.BorrowsByRef(parameter, method)
            && Requirement.Unrefined(parameter.Type) is UnionType union
            && union.Constituents.Any(StoredLocations.InCarrier);
    }

    public static string Type(IMistType type)
    {
        if(OptionalUnion.InnerType(Requirement.Unrefined(TypeNameEmitter.Closed(type))) is { } payload)
        {
            UsesOptional = true;
            return $"{TypeNames.Of("MistOptionalLoan")}<{TypeNameEmitter.EmitInferable(payload)}>";
        }

        return $"{TypeNameEmitter.EmitInferable(type)}.Borrow";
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
        writer.WriteLine("public readonly ref struct MistOptionalLoan<T> where T : struct");
        using(writer.Block())
        {
            writer.WriteLine("private readonly ref T? native;");
            writer.WriteLine("private readonly ref T member;");
            writer.WriteLine("private readonly bool adapted;");
            writer.WriteBlankLine();
            writer.WriteLine("public MistOptionalLoan(ref T? native) { this.native = ref native; }");
            writer.WriteLine("public MistOptionalLoan(ref T member) { this.member = ref member; adapted = true; }");
            writer.WriteBlankLine();
            writer.WriteLine("public T? Value => adapted ? member : native;");
            writer.WriteLine("public ref T? Native => ref native;");
            writer.WriteLine("public ref readonly T? ReadonlyNative => ref (adapted ? ref (new T?[] { member })[0] : ref native);");
            writer.WriteLine($"public ref T Member => ref (adapted ? ref member : ref {NullableLocations.Value("native")});");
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
        writer.WriteBlankLine();
        writer.WriteLine("public readonly ref struct Borrow");
        using(writer.Block())
        {
            writer.WriteLine($"private readonly ref {name} native;");
            writer.WriteLine("private readonly byte tag;");
            foreach(var entry in entries)
            {
                writer.WriteLine($"private readonly ref {TypeNameEmitter.EmitErased(entry.Member)} member{entry.Tag};");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public Borrow(ref {name} native) {{ this.native = ref native; }}");
            foreach(var entry in entries)
            {
                var type = TypeNameEmitter.EmitErased(entry.Member);
                var accessor = UnionCarrierNames.StoredAccessor(entry.Member, union);
                if(Member(union, entry.Member) == accessor)
                {
                    writer.WriteLine($"public Borrow(ref {type} member) {{ member{entry.Tag} = ref member; tag = {entry.Tag}; }}");
                }

                writer.WriteLine($"public ref {type} {accessor} => ref (tag == {entry.Tag} ? ref member{entry.Tag} : ref native.{accessor});");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public ref {name} Native => ref native;");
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