using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

/// <summary>
/// The type arguments every call to a generic method was bound with, recorded as calls are bound for
/// the reason <see cref="VariadicUseRegistry"/> records widths: an inferred call writes no type
/// argument, so the call site is the only thing that knows. Arguments written inside a generic body
/// are recorded as they were bound, still open; what a target does with them is no part of this.
/// </summary>
internal sealed class GenericCallRegistry
{
    private readonly Dictionary<Method, List<(ConstructedType? Receiver, IReadOnlyList<IMistType> Arguments)>> calls = [];

    private readonly List<Method> blockCalls = [];

    private readonly List<ExtensionPropertyAccessExpression> blockReads = [];

    public void Record(Method method, IReadOnlyList<IMistType> typeArguments, ConstructedType? receiver = null)
    {
        if(method.TypeParametersList.Count == 0)
        {
            if(method.DeclaringBlock is { TypeParametersList.Count: > 0 })
            {
                blockCalls.Add(method);
            }

            return;
        }

        if(!calls.TryGetValue(method, out var recorded))
        {
            recorded = [];
            calls[method] = recorded;
        }

        recorded.Add((receiver, typeArguments));
    }

    public IReadOnlyList<(ConstructedType? Receiver, IReadOnlyList<IMistType> Arguments)> OnReceivers(Method method)
    {
        return calls.TryGetValue(method, out var recorded) ? recorded : [];
    }

    public void Absorb(GenericCallRegistry attempted)
    {
        foreach(var (method, recorded) in attempted.calls)
        {
            foreach(var (receiver, arguments) in recorded)
            {
                Record(method, arguments, receiver);
            }
        }

        blockCalls.AddRange(attempted.blockCalls);
        blockReads.AddRange(attempted.blockReads);
    }

    /// <summary>
    /// The calls of an extension method that declares no type parameter in a block that does. The called method holds
    /// what the receiver closed the block's parameters with.
    /// </summary>
    public IReadOnlyList<Method> OfBlocks()
    {
        return blockCalls;
    }

    public void Record(ExtensionPropertyAccessExpression read)
    {
        if(read.Block is { TypeParametersList.Count: > 0 })
        {
            blockReads.Add(read);
        }
    }

    public IReadOnlyList<ExtensionPropertyAccessExpression> Reads()
    {
        return blockReads;
    }

    public IEnumerable<(Method Method, IReadOnlyList<IMistType> TypeArguments)> All()
    {
        foreach(var (method, recorded) in calls)
        {
            foreach(var (_, typeArguments) in recorded)
            {
                yield return (method, typeArguments);
            }
        }
    }
}