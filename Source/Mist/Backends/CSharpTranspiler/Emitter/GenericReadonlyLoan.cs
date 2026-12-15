using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class GenericReadonlyLoan
{
    [field: ThreadStatic]
    public static bool Used { get; set; }

    public static bool Applies(Parameter parameter, Method? method)
    {
        return method is not null && !method.Modifiers.IsRef && BorrowedCarrier.IsReadonly(parameter)
            && Requirement.Unrefined(parameter.Type) is TypeParameter { IsDependent: false };
    }

    public static string Type(IMistType type)
    {
        return RuntimeType(TypeNameEmitter.EmitInferable(type));
    }

    public static string RuntimeType(string type)
    {
        Used = true;
        return $"{TypeNames.Of("MistGenericReadonlyLoan")}<{type}>";
    }

    public static void Emit(CSharpWriter writer)
    {
        var access = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        writer.WriteLine("public readonly ref struct MistGenericReadonlyLoan<T>");
        using(writer.Block())
        {
            writer.WriteLine("public delegate T ReadMember(in byte location);");
            writer.WriteLine("private readonly ref readonly T native;");
            writer.WriteLine("private readonly ref readonly byte member;");
            writer.WriteLine("private readonly ReadMember? read;");
            writer.WriteBlankLine();
            writer.WriteLine("public MistGenericReadonlyLoan(in T native) { this.native = ref native; }");
            writer.WriteLine("private MistGenericReadonlyLoan(byte tag, in byte member, ReadMember read) { Tag = tag; this.member = ref member; this.read = read; }");
            writer.WriteBlankLine();
            // The managed reference keeps the lender alive while the reader preserves its concrete member type.
            writer.WriteLine($"public static MistGenericReadonlyLoan<T> Adapt<TMember>(byte tag, in TMember member, ReadMember read) => new(tag, in {access}.As<TMember, byte>(ref {access}.AsRef(in member)), read);");
            writer.WriteLine($"public static ref readonly TMember Member<TMember>(in byte member) => ref {access}.As<byte, TMember>(ref {access}.AsRef(in member));");
            writer.WriteLine("public byte Tag { get; }");
            writer.WriteLine("public ref readonly TMember AdaptedMember<TMember>() => ref Member<TMember>(in member);");
            writer.WriteLine("public T Value => read is null ? native : read(in member);");
            writer.WriteLine("public ref readonly T ReadonlyNative => ref (read is null ? ref native : ref (new T[] { Value })[0]);");
        }
    }
}