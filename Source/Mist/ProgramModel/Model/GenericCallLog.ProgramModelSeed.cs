using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model;

internal interface IGenericCallFacts
{
    IExtensionBlock? BlockOf(IMethod method);
}

internal interface IBlockPropertyRead
{
    IExtensionBlock? ReadBlock { get; }
}

internal sealed class GenericCallGroup(IMethod method)
{
    private readonly List<IReadOnlyList<IMistType>> arguments = [];

    public IMethod Method { get; } = method;

    public IReadOnlyList<IReadOnlyList<IMistType>> Arguments => arguments;

    internal void Add(IReadOnlyList<IMistType> typeArguments)
    {
        arguments.Add(typeArguments);
    }
}

internal sealed class GenericCallLog(IGenericCallFacts facts)
{
    private readonly Dictionary<IMethod, GenericCallGroup> byMethod = [];
    private readonly List<GenericCallGroup> calls = [];
    private readonly List<IMethod> blockCalls = [];
    private readonly List<IBlockPropertyRead> blockReads = [];

    public IReadOnlyList<GenericCallGroup> Calls => calls;

    public IReadOnlyList<IMethod> BlockCalls => blockCalls;

    public IReadOnlyList<IBlockPropertyRead> BlockReads => blockReads;

    public void Record(IMethod method, IReadOnlyList<IMistType> typeArguments)
    {
        if(method.TypeParameters.Count > 0)
        {
            GroupOf(method).Add(typeArguments);
        }
        else if(IsGeneric(facts.BlockOf(method)))
        {
            blockCalls.Add(method);
        }
    }

    public void RecordRead(IBlockPropertyRead read)
    {
        if(IsGeneric(read.ReadBlock))
        {
            blockReads.Add(read);
        }
    }

    public void Absorb(GenericCallLog attempted)
    {
        foreach(var group in attempted.calls)
        {
            foreach(var typeArguments in group.Arguments)
            {
                Record(group.Method, typeArguments);
            }
        }

        blockCalls.AddRange(attempted.blockCalls);
        blockReads.AddRange(attempted.blockReads);
    }

    private GenericCallGroup GroupOf(IMethod method)
    {
        if(!byMethod.TryGetValue(method, out var group))
        {
            group = new GenericCallGroup(method);
            byMethod.Add(method, group);
            calls.Add(group);
        }

        return group;
    }

    private static bool IsGeneric(IExtensionBlock? block)
    {
        return block is { TypeParameters.Count: > 0 };
    }
}