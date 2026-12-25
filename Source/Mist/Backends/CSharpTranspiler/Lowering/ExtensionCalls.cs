using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where an extension method Mist bound is called by its carrier rather than on its receiver. C# binds
/// a call written on an instance to any applicable instance member of the receiver's type before an
/// extension, and an intrinsic or projected receiver has CLR members its Mist declaration does not show,
/// so the instance spelling can run a member the program never bound and the analysis never judged.
/// The object's instance ToString, GetHashCode and Equals keep that spelling: every object has them, and
/// the analysis already reads an extension of that shape as the object's member.
/// </summary>
internal static class ExtensionCalls
{
    public static bool NeedsNonNullReceiver(IMistType receiver, Method method)
    {
        // Mist's nonoptional receiver excludes absence even when C# cannot constrain the generic argument.
        return TypeNameEmitter.Closed(receiver) is TypeParameter or PackElementType
            && method.DeclaringBlock?.ResolvedReceiverType is UnknownType;
    }

    public static IMistType? Extended(Method method)
    {
        return method.Modifiers.IsStatic ? null : (method.SourceDeclaration ?? method).DeclaringBlock?.ResolvedReceiverType;
    }

    public static string? Carrier(Method? method)
    {
        if(method is not { DeclaringBlock: { DeclarationNode: not null } block }
            || (!method.Modifiers.IsStatic
                && (method.Name, method.ParametersList.Count) is ("ToString", 0) or ("GetHashCode", 0) or ("Equals", 1)))
        {
            return null;
        }

        return TypeNames.Of(block.NamespaceName, block.CarrierName);
    }

    public static string? HeldCarrier(Method? method, IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter>? parameters)
    {
        return method?.DeclaringBlock is { } block && UnionSpecialization.MethodDeclaring(parameters) is { DeclaringType: null } copied
            && UnionSpecialization.HolderOf(copied, [.. arguments.TakeLast(UnionSpecialization.ParametersOf(copied).Count).Select(TypeNameEmitter.Closed)]) is { } holder
            ? $"{TypeNameEmitter.Emit(holder)}.{block.CarrierName}" : null;
    }
}