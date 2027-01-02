using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum LocalDeclarationForm
{
    None,
    Typed,
    Inferred,
    InferredTuple,
    TypedTuple,
    Uninitialized,
}

internal enum WithTailForm
{
    None,
    Inferred,
    Typed,
    Discard,
    Push,
}

internal enum DeconstructionSourceStatus
{
    Ready,
    PriorFailure,
    NotTuple,
    WrongArity,
}

internal enum DeconstructionResult
{
    Unsupported,
    Inferred,
    TypedLiteral,
    TypedReads,
}

internal readonly struct DeconstructionSource
{
    public DeconstructionSourceStatus Status { get; }
    public IReadOnlyList<IMistType>? Elements { get; }
    public int ActualCount { get; }

    public DeconstructionSource(DeconstructionSourceStatus status, IReadOnlyList<IMistType>? elements, int actualCount)
    {
        Status = status;
        Elements = elements;
        ActualCount = actualCount;
    }
}

internal readonly struct DeconstructionTarget
{
    public IMistType Type { get; }
    public bool TypeIsFailed { get; }
    public bool IsFailed { get; }

    public DeconstructionTarget(IMistType resolved, bool typeIsFailed, bool isFailed)
    {
        Type = resolved;
        TypeIsFailed = typeIsFailed;
        IsFailed = isFailed;
    }
}

internal static class DeclarationBinding
{
    public static LocalDeclarationForm LocalForm(StatementNode node)
    {
        return node switch
        {
            VariableDeclarationStatementStatementNode { VariableDeclaration: TypedVariableDeclarationVariableDeclarationStatementNode } => LocalDeclarationForm.Typed,
            VariableDeclarationStatementStatementNode { VariableDeclaration: InferredVariableDeclarationVariableDeclarationStatementNode } => LocalDeclarationForm.Inferred,
            VariableDeclarationStatementStatementNode { VariableDeclaration: VarTupleDeconstructionVariableDeclarationStatementNode } => LocalDeclarationForm.InferredTuple,
            VariableDeclarationStatementStatementNode { VariableDeclaration: TypedTupleDeconstructionVariableDeclarationStatementNode } => LocalDeclarationForm.TypedTuple,
            UninitializedVariableStatementStatementNode => LocalDeclarationForm.Uninitialized,
            _ => LocalDeclarationForm.None,
        };
    }

    public static WithTailForm TailForm(StatementNode node)
    {
        return node switch
        {
            WithVarDeclarationStatementStatementNode => WithTailForm.Inferred,
            WithTypedDeclarationStatementStatementNode => WithTailForm.Typed,
            WithDiscardDeclarationStatementStatementNode => WithTailForm.Discard,
            WithPushStatementStatementNode => WithTailForm.Push,
            _ => WithTailForm.None,
        };
    }

    public static bool IsReadonlyBinding(bool hasReadonlyModifier, OwnershipSpecifierNode? specifier)
    {
        return hasReadonlyModifier || specifier is ReadonlyRefSpecifierOwnershipSpecifierNode;
    }

    public static bool IsDiscard(string name)
    {
        return name == "_";
    }

    public static DeconstructionSource CheckSource(IMistType source, bool priorFailure, int targetCount)
    {
        if(priorFailure)
        {
            return new DeconstructionSource(DeconstructionSourceStatus.PriorFailure, null, 0);
        }

        if(source is not ITupleType tuple)
        {
            return new DeconstructionSource(DeconstructionSourceStatus.NotTuple, null, 0);
        }

        var elements = tuple.ElementTypes;
        var actual = elements.Count;
        return actual == targetCount
            ? new DeconstructionSource(DeconstructionSourceStatus.Ready, elements, actual)
            : new DeconstructionSource(DeconstructionSourceStatus.WrongArity, null, actual);
    }

    public static DeconstructionTarget PlanTarget(
        IMistType? elementType, IMistType recoveryType, IMistType? declaredType, bool declaredTypeFailed, bool elementFailed)
    {
        return new DeconstructionTarget(declaredType ?? elementType ?? recoveryType, declaredTypeFailed, elementType is null || elementFailed);
    }

    public static DeconstructionResult Complete(
        DeconstructionSourceStatus source, IReadOnlyList<TypeResolution> declared, bool isLiteral)
    {
        if(source != DeconstructionSourceStatus.Ready)
        {
            return DeconstructionResult.Unsupported;
        }

        if(declared.Count == 0)
        {
            return DeconstructionResult.Inferred;
        }

        for(var i = 0; i < declared.Count; i++)
        {
            if(declared[i].IsFailed)
            {
                return DeconstructionResult.Unsupported;
            }
        }

        return isLiteral ? DeconstructionResult.TypedLiteral : DeconstructionResult.TypedReads;
    }
}