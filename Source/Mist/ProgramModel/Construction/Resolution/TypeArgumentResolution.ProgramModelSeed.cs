using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface ITypeArgumentEntities : IPackSlots, IStorageArgumentEntities, ILiftedArgumentEntities
{
    bool IsDependent(ITypeParameter slot);
    bool IsPack(ITypeParameter slot);
    bool IsProjected(ITypeParameter slot);
    IMistType? SlotValue(TypeArgumentNode written, ITypeParameter slot);
    IMistType? Refinement(IMistType argument, ITypeParameter slot);
    IMistType? SpreadOperand(IMistType argument);
    void RefuseSpread(SyntaxNode written, IMistType operand);
    void RefuseForm(TypeArgumentNode written);
}

internal static class TypeArgumentResolution
{
    public static List<IMistType> Resolve(
        TypeArgumentListNode syntax, IReadOnlyList<ITypeParameter>? parameters, bool isArray, ITypeArgumentEntities entities)
    {
        var count = syntax.TypeArguments.Length + 1;
        var arguments = new List<IMistType>(count);
        for(var i = 0; i < count; i++)
        {
            arguments.Add(Argument(NodeAt(syntax, i), SlotAt(parameters, count, i, entities), isArray && i == 0, entities));
        }

        return arguments;
    }

    public static List<IMistType> ResolveJudgingSpreads(
        TypeArgumentListNode syntax, IReadOnlyList<ITypeParameter>? parameters, bool isArray, ITypeArgumentEntities entities)
    {
        var arguments = Resolve(syntax, parameters, isArray, entities);
        if(parameters is null)
        {
            return arguments;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            if(entities.SpreadOperand(arguments[i]) is { } operand && !PackPlacement.AcceptsSpread(parameters, arguments.Count, i, entities))
            {
                entities.RefuseSpread(SpreadAnchor(NodeAt(syntax, i)), operand);
                arguments[i] = entities.Failure;
            }
        }

        return arguments;
    }

    private static IMistType Argument(TypeArgumentNode written, ITypeParameter? slot, bool isElement, ITypeArgumentEntities entities)
    {
        var position = isElement ? StoragePosition.ArrayElement : StoragePosition.None;
        if(slot is null)
        {
            return Written(written, position, entities);
        }

        if(entities.IsDependent(slot) && !entities.IsPack(slot) && entities.SlotValue(written, slot) is { } value)
        {
            return value;
        }

        var argument = Written(written, entities.IsProjected(slot) ? StoragePosition.ProjectedArgument : position, entities);
        return entities.Refinement(argument, slot) ?? argument;
    }

    private static IMistType Written(TypeArgumentNode written, StoragePosition position, ITypeArgumentEntities entities)
    {
        switch(written)
        {
            case TypeReferenceTypeArgumentTypeArgumentNode plain:
                return StorageArguments.ResolvePlain(plain, position, entities);

            case QualifiedTypeArgumentTypeArgumentNode storage:
                return StorageArguments.Resolve(storage, position, entities);

            default:
                if(LiftedArguments.Lift(written, entities) is { } lifted)
                {
                    return lifted;
                }

                entities.RefuseForm(written);
                return entities.Failure;
        }
    }

    private static ITypeParameter? SlotAt(IReadOnlyList<ITypeParameter>? parameters, int written, int position, IPackSlots slots)
    {
        return parameters is not null && PackPlacement.SlotAt(parameters, written, position, slots) is { } slot ? parameters[slot] : null;
    }

    private static TypeArgumentNode NodeAt(TypeArgumentListNode syntax, int position)
    {
        return position == 0 ? syntax.TypeArgument : syntax.TypeArguments[position - 1];
    }

    private static SyntaxNode SpreadAnchor(TypeArgumentNode written)
    {
        return written is TypeReferenceTypeArgumentTypeArgumentNode plain ? plain.Type.First : written;
    }
}