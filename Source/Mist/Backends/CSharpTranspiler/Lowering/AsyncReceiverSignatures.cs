using Mist.ProgramAnalysis;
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
    private static IReadOnlySet<object>? lent;

    public static bool Writes(object member, StructType receiver)
    {
        return inScope?.GetValueOrDefault((member, receiver)) == true;
    }

    public static bool WritesThroughRebind(object member, StructType receiver)
    {
        return rebinding?.Contains((member, receiver)) == true;
    }

    public static bool TakesLoan(object member)
    {
        return lent?.Contains(member) == true;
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
        foreach(var receiver in SourceTypes.Of(model).OfType<StructType>())
        {
            foreach(var owner in Declarations(receiver, model))
            {
                foreach(var method in owner.EnumerateDelegates().Where(AsyncPromotion.EmitsAsync))
                {
                    var declaration = AsyncPromotion.Declaration(method);
                    record(declaration, declaration.Modifiers, declaration.Body);
                }

                foreach(var property in owner.PropertiesList)
                {
                    recordAccessor(property.Getter, property.Modifiers);
                    recordAccessor(property.Setter, property.Modifiers);
                }

                foreach(var indexer in owner.IndexersList)
                {
                    recordAccessor(indexer.Getter, indexer.Modifiers);
                    recordAccessor(indexer.Setter, indexer.Modifiers);
                }
            }

            void recordAccessor(PropertyAccessor? accessor, MemberModifiers modifiers)
            {
                if(accessor is not null && AsyncPromotion.IsPromoted(accessor))
                {
                    record(accessor, accessor.OwnModifiers ?? modifiers, accessor.Body ?? (object?)accessor.ExpressionBody);
                }
            }

            void record(object member, MemberModifiers modifiers, object? body)
            {
                if(signatures.TryAdd((member, receiver), false))
                {
                    signatures[(member, receiver)] = AsyncReceiverWrites.Of(receiver, modifiers, body, followsRebinds: false);
                    if(!signatures[(member, receiver)] && AsyncReceiverWrites.Of(receiver, modifiers, body))
                    {
                        _ = rebinds.Add((member, receiver));
                    }
                }
            }
        }

        var scope = Enter(signatures, rebinds);
        lent = AsyncReceiverLoans.Of(model);
        return scope;
    }

    internal static IDisposable Enter(IReadOnlyDictionary<(object Member, StructType Receiver), bool> signatures,
        IReadOnlySet<(object Member, StructType Receiver)>? rebinds = null)
    {
        var scope = new Scope(inScope, rebinding, lent);
        inScope = signatures;
        rebinding = rebinds;
        lent = null;
        return scope;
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
        IReadOnlySet<(object Member, StructType Receiver)>? outerRebinding, IReadOnlySet<object>? outerLent) : IDisposable
    {
        public void Dispose()
        {
            inScope = outer;
            rebinding = outerRebinding;
            lent = outerLent;
        }
    }
}