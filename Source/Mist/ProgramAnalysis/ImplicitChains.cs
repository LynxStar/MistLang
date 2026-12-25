using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Class and struct chain rules share this decision. Ambient class bases stay with Roslyn
/// because projection can omit constructors and optional or params parameters.
/// </summary>
internal static class ImplicitChains
{
    public static object? Of(ConcreteType? derived)
    {
        return ImplicitConstructorSelection.Of(derived);
    }

    public static MistType? UnsatisfiedBase(Constructor constructor)
    {
        return constructor is { ChainKind: ConstructorChainKind.None, Modifiers.IsStatic: false, DeclaringType: ClassType { BaseType: { } baseType } derived }
            && PurityJudge.DefinitionOf(baseType) is ClassType { IsIntrinsic: false, Assembly.Kind: not MistAssemblyKind.Ambient }
            && Of(derived) is null
            ? baseType
            : null;
    }

    public static MistType? UnsatisfiedStructBase(Constructor constructor)
    {
        return constructor is { ChainKind: ConstructorChainKind.None, Modifiers.IsStatic: false, DeclaringType: StructType { BaseType: { } baseType } derived }
            && PurityJudge.DefinitionOf(baseType) is StructType { IsIntrinsic: false }
            && Of(derived) is null
            ? baseType
            : null;
    }
}