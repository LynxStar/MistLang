using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class WaitFacts : IWaitFacts
{
    private readonly OrderedDictionary<MethodKey, WaitMember> readings = [];
    private readonly MemberWaits waits;

    public WaitFacts(FlowGraphs flowGraphs, ClosedProgram program)
    {
        foreach(var signature in program.Declarations.SelectMany(type => type.Members).Select(member => member.Signature))
        {
            var key = signature.Key;
            var declaration = Source(key.Declaration);
            readings.Add(key, declaration is ConcreteType ? WaitMember.Release(key.Owner)
                : new WaitMember(declaration, key.Owner, signature.Closing)
                {
                    Binding = slot => signature.Writer?.Bindings.FirstOrDefault(binding =>
                        ReferenceEquals(Declaration(binding.Slot.Declaration), slot)) is { } answer ? Declaration(answer.Target.Declaration) : null,
                });
        }

        waits = MemberWaits.Analyze(flowGraphs, readings.Values);
        Members = [.. readings.Where(pair => waits.CanWait(pair.Value)).Select(pair => pair.Key)];
        Types = waits.WaitingTypes.ToImmutableHashSet(Defaultability.ClosingComparer);
    }

    public ImmutableHashSet<MethodKey> Members { get; }

    public ImmutableHashSet<IMistType> Types { get; }

    public bool Suspends(MethodKey owner, Operation operation)
    {
        return operation switch
        {
            Call call => readings.TryGetValue(call.Target, out var target) && waits.Suspends(target),
            Invoke { Function: Constant { Kind: ConstantKind.LocalFunction, Value: LoweredLocal { Origin: Method method } } } =>
                waits.Suspends(readings[owner] with { Declaration = method }),
            Attempt attempt => waits.Suspends(readings[owner], attempt.Origin!, attempt.Function.Type),
            Invoke invoke => waits.Suspends(readings[owner], invoke.Origin!, invoke.Function.Type),
            _ => false,
        };
    }

    public bool Waits(MethodKey owner, LoweredFunction function, IMistType? type)
    {
        return waits.Waits(readings[owner], function.Origin, function.Origin is Method ? null : type);
    }

    private static object Declaration(Method method)
    {
        return method is MemberBody body ? body.SetterFor ?? body.Origin : method;
    }

    private static object Source(Method method)
    {
        return method switch
        {
            MemberBody { Origin: PropertyAccessor setter } => setter,
            MemberBody { Origin: Property property } => property.Getter!,
            MemberBody { Origin: Indexer indexer } => indexer.Getter!,
            MemberBody { Origin: ConcreteType type } => type,
            MemberBody body => body.Body!,
            _ => method,
        };
    }
}