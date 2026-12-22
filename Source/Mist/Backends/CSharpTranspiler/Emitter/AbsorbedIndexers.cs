using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The indexers a derived struct declares again for its ancestors, root first. One with a suspending accessor is left
/// out because <see cref="AsyncAccessorReceiver.InheritedIndexerPosition(StructType, IMistType)"/> refuses every use of
/// it. So are indexers the base clause closes to one C# signature: C# admits only one of them on the struct, and
/// keeping either would answer calls bound to the other. One of those that fills an abstract's slot implements it explicitly.
/// </summary>
internal static class AbsorbedIndexers
{
    public static IReadOnlyList<(Indexer Indexer, IReadOnlyList<ConstructedType> Path)> Of(StructType type, FlattenedStruct flattened)
    {
        return Inherited(type, flattened).FindAll(each => !each.Contested).ConvertAll(each => (each.Indexer, each.Path));
    }

    public static void EmitContestedAnswers(
        StructType type, FlattenedStruct flattened, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var contested = Inherited(type, flattened).FindAll(each => each.Contested);
        var written = new List<IMistType>();
        foreach(var ancestor in contested.Count == 0 ? [] : flattened.Ancestors.Reverse())
        {
            var fillers = ConformanceAnalyzer.Fillers(ancestor.Definition).ToList();
            var inheritance = TypeSubstitution.ForPath(receiver: null, ancestor.Path, interner: null);
            foreach(var (reached, definition, substitution) in AbstractInheritance.Reached(TypeSlots.Reached(ancestor.Definition), interner: null))
            {
                var closing = inheritance.Apply(reached, interner: null);
                if(definition.IndexersList.Count == 0 || !InheritedAbstracts.Holds(type, closing) || written.Exists(other => ContextKeys.Same(other, closing)))
                {
                    continue;
                }

                written.Add(closing);
                var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing);
                foreach(var slot in definition.IndexersList)
                {
                    var answer = ConformanceAnswers.Indexer(slot, substitution, fillers, interner: null);
                    if(contested.Find(each => ReferenceEquals(each.Indexer, answer)) is { Indexer: { } indexer } found)
                    {
                        using var closed = TypeEmitter.Substituting(found.Path);
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        IndexerEmitter.Emit(indexer, emitReadonly: false, readonlyGetter: false, writer, diagnostics, absorbing: type, answering: (interfaceName, slot));
                    }
                }
            }
        }
    }

    private static List<(Indexer Indexer, IReadOnlyList<ConstructedType> Path, bool Contested)> Inherited(StructType type, FlattenedStruct flattened)
    {
        var inherited = flattened.Ancestors.SelectMany(ancestor => ancestor.Definition.IndexersList.Select(indexer => (Indexer: indexer, ancestor.Path)))
            .Where(each => !AsyncPromotion.IsPromoted(each.Indexer.Getter) && !AsyncPromotion.IsPromoted(each.Indexer.Setter)).ToList();
        if(inherited.Count == 0)
        {
            return [];
        }

        var taken = type.IndexersList.Select(indexer => Signature(indexer, []))
            .Concat(flattened.Ancestors.SelectMany(ancestor => ancestor.Definition.IndexersList.Select(indexer => Signature(indexer, ancestor.Path))))
            .CountBy(signature => signature, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

        return inherited.ConvertAll(each => (each.Indexer, each.Path, taken[Signature(each.Indexer, each.Path)] > 1));
    }

    private static string Signature(Indexer indexer, IReadOnlyList<ConstructedType> path)
    {
        using var closed = TypeEmitter.Substituting(path);
        return $"{OverloadNames.Marker(indexer)}({string.Join(",", indexer.ParametersList.Select(OverloadNames.ParameterKey))})";
    }
}