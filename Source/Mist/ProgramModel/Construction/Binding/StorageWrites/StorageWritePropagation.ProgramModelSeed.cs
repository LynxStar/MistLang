using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

internal interface IStorageWriteMember
{
}

internal interface IStorageWriteBody
{
    IReadOnlyCollection<ITypeParameter> Direct { get; }

    IReadOnlyCollection<ITypeParameter> Defaulted { get; }

    IReadOnlyCollection<ITypeParameter> Constructed { get; }

    int CallCount { get; }

    bool IsInScope(ITypeParameter parameter);

    (IStorageWriteMember, bool) CalleeOf(int call);

    IReadOnlyCollection<ITypeParameter> Passed(int call, ITypeParameter parameter);

    void TakeDefault(int call, ITypeParameter parameter);

    void Construct(int call, ITypeParameter parameter);
}

internal interface IStorageWriteSignatures
{
    IReadOnlyCollection<ITypeParameter> WritesOf(IStorageWriteMember member, bool isStore);
}

internal sealed class StorageWriteSummary(IStorageWriteMember member, bool isStore, IStorageWriteBody body)
{
    private readonly HashSet<ITypeParameter> writes = [];

    public IStorageWriteMember Member { get; } = member;

    public bool IsStore { get; } = isStore;

    public IStorageWriteBody Body { get; } = body;

    public IReadOnlyCollection<ITypeParameter> Writes => writes;

    public bool Absorb(IReadOnlyCollection<ITypeParameter> parameters)
    {
        var grew = false;

        foreach(var parameter in parameters)
        {
            grew |= Body.IsInScope(parameter) && writes.Add(parameter);
        }

        return grew;
    }
}

internal sealed class StorageWriteSolution(IStorageWriteSignatures signatures)
{
    private readonly Dictionary<(IStorageWriteMember, bool), StorageWriteSummary> byMember = [];
    private readonly List<StorageWriteSummary> summaries = [];

    public IReadOnlyList<StorageWriteSummary> Summaries => summaries;

    public StorageWriteSummary? Find(IStorageWriteMember member, bool isStore)
    {
        return byMember.GetValueOrDefault((member, isStore));
    }

    public void Add(IStorageWriteMember member, bool isStore, IStorageWriteBody body)
    {
        var summary = new StorageWriteSummary(member, isStore, body);
        byMember.Add((member, isStore), summary);
        summaries.Add(summary);

        if(member is IConstructor)
        {
            _ = summary.Absorb(signatures.WritesOf(member, false));
        }
    }

    public IReadOnlyCollection<ITypeParameter> WritesOf(IStorageWriteMember member, bool isStore)
    {
        return Find(member, isStore)?.Writes ?? signatures.WritesOf(member, isStore);
    }

    public void Solve()
    {
        foreach(var summary in summaries)
        {
            _ = summary.Absorb(summary.Body.Direct);
        }

        CloseParameters();
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var summary in summaries)
            {
                changed |= Inherit(summary);
            }
        }
    }

    private bool Inherit(StorageWriteSummary caller)
    {
        var grew = false;

        for(var call = 0; call < caller.Body.CallCount; call++)
        {
            var (callee, isStore) = caller.Body.CalleeOf(call);
            var written = WritesOf(callee, isStore);

            foreach(var parameter in ReferenceEquals(written, caller.Writes) ? [.. written] : written)
            {
                grew |= caller.Absorb(caller.Body.Passed(call, parameter));
            }
        }

        return grew;
    }

    private void CloseParameters()
    {
        var closed = new HashSet<(int Caller, int Call, ITypeParameter Parameter, bool IsConstructed)>();
        var changed = true;

        while(changed)
        {
            changed = false;

            for(var caller = 0; caller < summaries.Count; caller++)
            {
                var body = summaries[caller].Body;

                for(var call = 0; call < body.CallCount; call++)
                {
                    var (member, isStore) = body.CalleeOf(call);

                    if(Find(member, isStore) is not { } callee)
                    {
                        continue;
                    }

                    foreach(var parameter in callee.Body.Defaulted.ToList())
                    {
                        if(closed.Add((caller, call, parameter, false)))
                        {
                            body.TakeDefault(call, parameter);
                            changed = true;
                        }
                    }

                    foreach(var parameter in callee.Body.Constructed.ToList())
                    {
                        if(closed.Add((caller, call, parameter, true)))
                        {
                            body.Construct(call, parameter);
                            changed = true;
                        }
                    }
                }
            }
        }
    }
}

internal sealed class StorageWriteAnswer(IReadOnlyCollection<ITypeParameter>? writes)
{
    public IReadOnlyCollection<ITypeParameter>? Writes { get; } = writes;

    public bool IsDeferred => Writes is null;
}

internal sealed class StorageWriteLedger
{
    private StorageWriteSolution? solution;
    private bool isSolving;

    public bool Begin()
    {
        if(isSolving || solution is not null)
        {
            return false;
        }

        isSolving = true;
        return true;
    }

    public void Settle(StorageWriteSolution solved)
    {
        solution = solved;
    }

    public void End()
    {
        isSolving = false;
    }

    public StorageWriteAnswer Read(IStorageWriteMember member, bool isStore)
    {
        return new StorageWriteAnswer(isSolving ? null : solution?.WritesOf(member, isStore && member is not IMethod));
    }
}