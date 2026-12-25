using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncReceiverSignatures
{
    [ThreadStatic]
    private static IReadOnlyDictionary<(object Member, StructType Receiver), bool>? inScope;

    [ThreadStatic]
    private static IReadOnlySet<(object Member, StructType Receiver)>? rebinding;

    [ThreadStatic]
    private static IReadOnlySet<(object Member, StructType Receiver)>? losing;

    [ThreadStatic]
    private static IReadOnlyDictionary<object, bool>? lent;

    [ThreadStatic]
    private static IReadOnlySet<object>? writingDefaults;

    public static bool Writes(object member, StructType receiver)
    {
        return inScope?.GetValueOrDefault((member, receiver)) == true;
    }

    public static bool WritesThroughRebind(object member, StructType receiver)
    {
        return rebinding?.Contains((member, receiver)) == true;
    }

    public static bool LosesWrites(object member, StructType receiver)
    {
        return losing?.Contains((member, receiver)) == true;
    }

    public static bool IsWritingDefault(Method method)
    {
        return writingDefaults?.Contains(method) == true;
    }

    public static bool TakesLoan(object member)
    {
        return lent?.GetValueOrDefault(member) == true;
    }

    public static bool RefusesLoan(object member)
    {
        return lent?.TryGetValue(member, out var takes) == true && !takes;
    }

    public static bool MayAliasReceiver(Method method)
    {
        // The receiver and a ref argument may name the same storage even when the receiver is readonly.
        return method.ParametersList.Exists(parameter => parameter.Modifier.IsRef) && AsyncPromotion.EmitsAsync(method);
    }

    public static IDisposable Enter(Model model)
    {
        var signatures = new Dictionary<(object, StructType), bool>();
        var rebinds = new HashSet<(object, StructType)>();
        var losses = new HashSet<(object, StructType)>();
        var restating = new HashSet<StructType>();
        var blocking = new HashSet<StructType>();
        var copying = new List<(object Member, StructType Receiver, MemberModifiers Modifiers, object? Body)>();
        foreach(var receiver in EmittedSources.Types(model).OfType<StructType>())
        {
            var answered = Answers(receiver);
            foreach(var owner in Declarations(receiver, model))
            {
                var contract = owner as AbstractType;
                foreach(var method in owner.EnumerateDelegates())
                {
                    var declaration = AsyncPromotion.Declaration(method);
                    if(AsyncPromotion.EmitsAsync(method))
                    {
                        record(declaration, declaration.Modifiers, declaration.Body, answered && (contract is null || method.Modifiers.IsAsync), contract);
                    }

                    if(contract is not null && method is { Body: not null, Modifiers.IsStatic: false } && (answered || !method.Modifiers.IsAsync))
                    {
                        _ = (method.Modifiers.IsAsync ? restating : blocking).Add(receiver);
                    }

                    if(answered && contract is not null && declaration is { Body: { } body, Modifiers.IsStatic: false }
                        && !(method.Modifiers.IsAsync && signatures[(declaration, receiver)]) && AsyncReceiverWrites.ThroughQualified(receiver, body, contract))
                    {
                        _ = losses.Add((declaration, receiver));
                    }
                }

                foreach(var property in owner.PropertiesList)
                {
                    recordAccessor(property.Getter, property.Modifiers, contract);
                    recordAccessor(property.Setter, property.Modifiers, contract);
                }

                foreach(var indexer in owner.IndexersList)
                {
                    recordAccessor(indexer.Getter, indexer.Modifiers, contract);
                    recordAccessor(indexer.Setter, indexer.Modifiers, contract);
                }
            }

            void recordAccessor(PropertyAccessor? accessor, MemberModifiers modifiers, AbstractType? contract)
            {
                if(accessor is not null && AsyncPromotion.IsPromoted(accessor))
                {
                    record(accessor, accessor.OwnModifiers ?? modifiers, accessor.Body ?? (object?)accessor.ExpressionBody,
                        answered && contract is null, contract);
                }
            }

            void record(object member, MemberModifiers modifiers, object? body, bool followsQualified, AbstractType? contract)
            {
                if(signatures.TryAdd((member, receiver), false))
                {
                    signatures[(member, receiver)] = AsyncReceiverWrites.Of(receiver, modifiers, body, followsRebinds: false, followsQualified, contract);
                    if(!signatures[(member, receiver)] && AsyncReceiverWrites.Of(receiver, modifiers, body))
                    {
                        _ = rebinds.Add((member, receiver));
                    }
                    else if(!signatures[(member, receiver)] && contract is null)
                    {
                        copying.Add((member, receiver, modifiers, body));
                    }
                }
            }
        }

        var scope = Enter(signatures, rebinds, losses);
        StoredDefaults.InScope = [];
        for(var added = StoredDefaults.Asynchronous(restating); ;)
        {
            StoredDefaults.InScope = [.. StoredDefaults.InScope, .. added];
            rebinds.UnionWith(added.Select(entry => ((object)entry.Member, entry.Receiver)));
            var members = added.Count == 0 ? [] : copying.FindAll(each => AsyncReceiverWrites.Of(each.Receiver, each.Modifiers, each.Body, followsRebinds: false));
            rebinds.UnionWith(members.Select(each => (each.Member, each.Receiver)));
            _ = copying.RemoveAll(members.Contains);
            added = StoredDefaults.Synchronous(blocking.Where(receiver => ConformanceAnalyzer.ReceiverChain(receiver)
                .Any(link => link.Type.MethodsList.Exists(AsyncStructReceiver.AcceptsStorage))));
            if(added.Count == 0)
            {
                break;
            }
        }

        foreach(var entry in StoredDefaults.InScope.Where(entry => StoredDefaults.CompletesWriter(entry, losses)))
        {
            _ = losses.Add((entry.Restated.Method, entry.Receiver));
        }

        SlotWriters.InScope = SlotWriters.Of(model);
        lent = AsyncReceiverLoans.Of(model);
        return scope;
    }

    internal static IDisposable Enter(IReadOnlyDictionary<(object Member, StructType Receiver), bool> signatures,
        IReadOnlySet<(object Member, StructType Receiver)>? rebinds = null, IReadOnlySet<(object Member, StructType Receiver)>? losses = null)
    {
        var scope = new Scope(inScope, rebinding, losing, lent, StoredDefaults.InScope, writingDefaults, SlotWriters.InScope);
        inScope = signatures;
        writingDefaults = signatures.Where(entry => entry.Value).Select(entry => entry.Key.Member)
            .Where(member => member is Method { DeclaringType: AbstractType }).ToHashSet(ReferenceEqualityComparer.Instance);
        rebinding = rebinds;
        losing = losses;
        lent = null;
        StoredDefaults.InScope = null;
        SlotWriters.InScope = null;
        return scope;
    }

    private static bool Answers(StructType receiver)
    {
        return ConformanceAnalyzer.ReceiverChain(receiver).Any(link =>
            link.Type.ConformancesList.Count > 0 || link.Type.MethodsList.Exists(method => method.ImplementedClosing is not null));
    }

    private static IEnumerable<MemberType> Declarations(StructType receiver, Model model)
    {
        for(var owner = receiver; owner is not null; owner = owner.BaseType is { } parent ? PurityJudge.DefinitionOf(parent) as StructType : null)
        {
            yield return owner;
        }

        foreach(var (_, definition, _) in AbstractInheritance.Reached(SlotLift.Reached(receiver), model.TypeInterner))
        {
            yield return definition;
        }
    }

    private sealed class Scope(IReadOnlyDictionary<(object Member, StructType Receiver), bool>? outer,
        IReadOnlySet<(object Member, StructType Receiver)>? outerRebinding, IReadOnlySet<(object Member, StructType Receiver)>? outerLosing,
        IReadOnlyDictionary<object, bool>? outerLent, IReadOnlyList<StoredDefaults.Entry>? outerStored, IReadOnlySet<object>? outerDefaults, SlotWriters.Uses? outerWritten) : IDisposable
    {
        public void Dispose()
        {
            inScope = outer;
            rebinding = outerRebinding;
            losing = outerLosing;
            lent = outerLent;
            StoredDefaults.InScope = outerStored;
            writingDefaults = outerDefaults;
            SlotWriters.InScope = outerWritten;
        }
    }
}