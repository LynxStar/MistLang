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

    public static bool Writes(object member, StructType receiver)
    {
        return inScope?.GetValueOrDefault((member, receiver)) == true;
    }

    public static bool MayAliasReceiver(Method method)
    {
        // The receiver and a ref argument may name the same storage even when the receiver is readonly.
        return method.ParametersList.Exists(parameter => parameter.Modifier.IsRef) && AsyncPromotion.EmitsAsync(method);
    }

    public static IDisposable Enter(Model model)
    {
        var signatures = new Dictionary<(object, StructType), bool>();
        foreach(var receiver in SourceTypes.Of(model).OfType<StructType>())
        {
            foreach(var owner in Declarations(receiver, model))
            {
                foreach(var method in owner.EnumerateDelegates().Where(AsyncPromotion.EmitsAsync))
                {
                    var declaration = AsyncPromotion.Declaration(method);
                    var key = (declaration, receiver);
                    if(!signatures.ContainsKey(key))
                    {
                        signatures.Add(key, AsyncReceiverWrites.Of(receiver, declaration.Modifiers, declaration.Body));
                    }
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
                if(accessor is not null && AsyncPromotion.IsPromoted(accessor) && !signatures.ContainsKey((accessor, receiver)))
                {
                    signatures.Add((accessor, receiver), AsyncReceiverWrites.Of(receiver, accessor.OwnModifiers ?? modifiers,
                        accessor.Body ?? (object?)accessor.ExpressionBody));
                }
            }
        }

        return Enter(signatures);
    }

    internal static IDisposable Enter(IReadOnlyDictionary<(object Member, StructType Receiver), bool> signatures)
    {
        var scope = new Scope(inScope);
        inScope = signatures;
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

    private sealed class Scope(IReadOnlyDictionary<(object Member, StructType Receiver), bool>? outer) : IDisposable
    {
        public void Dispose()
        {
            inScope = outer;
        }
    }
}