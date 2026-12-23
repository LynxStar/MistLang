using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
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
        method = method?.SourceDeclaration ?? method;
        return method is not null && CanUseLoanSignature(method)
            && BorrowedCarrier.IsReadonly(parameter) && IsGeneric(parameter.Type);
    }

    public static bool AppliesTo(Constructor? constructor)
    {
        return constructor?.ParametersList.Exists(parameter => Applies(parameter, constructor)) == true;
    }

    private static bool IsGeneric(IMistType type)
    {
        return Requirement.Unrefined(type) is TypeParameter { IsDependent: false };
    }

    public static bool ReturnsLoan(Method? method)
    {
        method = method?.SourceDeclaration ?? method;
        return method is { Modifiers.ReturnsReadonlyRef: true } && method.ParametersList.Any(parameter => CanReturn(parameter, method));
    }

    public static bool CanReturn(Parameter parameter, Method method)
    {
        return method.Modifiers.ReturnsReadonlyRef && CanUseLoanSignature(method)
            && BorrowedCarrier.IsReadonly(parameter)
            && (IsGeneric(parameter.Type) || BorrowedCarrier.Supports(parameter.Type))
            && BodyEmitter.SameLocationType(parameter.Type, method.ReturnType);
    }

    private static bool CanUseLoanSignature(Method method)
    {
        return method.Modifiers is { IsClrProjected: false, IsIntrinsic: false } && !NativeSlotFills.Fills(method);
    }

    public static string RefPrefix(Method method)
    {
        return method.Modifiers.IsRef && !ReturnsLoan(method) ? "ref " : "";
    }

    public static string ForwardedResult(Method slot, Method? answer, string call)
    {
        var expectsLoan = ReturnsLoan(slot);
        var suppliesLoan = ReturnsLoan(answer ?? slot);
        if(expectsLoan == suppliesLoan)
        {
            return RefPrefix(slot) + call;
        }

        return expectsLoan ? $"new {Type(slot.ReturnType)}(in {call})" : $"ref {call}.ReadonlyNative";
    }

    public static string Lent(string value, Parameter parameter, Method method, IMistType type)
    {
        return BorrowedCarrier.PassesLoan(parameter, method) && Applies(parameter, method) ? $"new {Type(type)}({value})" : value;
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