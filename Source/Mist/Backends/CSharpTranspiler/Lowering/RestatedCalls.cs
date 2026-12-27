using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A default's call on <c>this</c> is bound among the members of its abstract (abstract-type-unification Requirement 15.4),
/// and C# resolves it again among the members of each type the default is restated on. <see cref="Answer"/> is the member
/// of the type that answers the slot, and <see cref="Rivalled(Method, int)"/> holds where the type has an overload beside it that
/// the abstract does not show, so that <see cref="OverloadPinning"/> has to give the arguments the slot's own types.
/// </summary>
internal static class RestatedCalls
{
    public static Method? Answer(Method selected)
    {
        return Reached(selected) is var (type, _, substitution) ? Answer(type, selected, substitution) : null;
    }

    public static bool Rivalled(Method selected, int arguments)
    {
        if(Reached(selected) is not var (type, reached, substitution))
        {
            return false;
        }

        var slot = selected.SourceDeclaration ?? selected;
        var answer = Answer(type, selected, substitution) ?? slot;

        return answer.ImplementedClosing is null && Methods(type).Any(each => !ReferenceEquals(each.Method, answer) && each.Method.Name == answer.Name
            && ValuePack.AcceptsCount(ValuePack.Expand(each.Method.ParametersList, each.Substitution, interner: null), arguments)
            && !reached.Exists(shown => shown.Abstract.MethodsList.Exists(member =>
                InterfaceHiding.SameMethodSignature(member, shown.Substitution, each.Method, each.Substitution))));
    }

    public static bool Rivalled(Indexer selected)
    {
        return DefaultMemberDuplication.Written is var (type, entry) && selected.DeclaringType is AbstractType
            && ConformanceAnalyzer.ReachedTypes([entry.Closing], interner: null, type).ToList() is var reached
            && ConformanceAnalyzer.ReceiverChain(type).Any(link => link.Type.IndexersList.Exists(own =>
                own.ParametersList.Count == selected.ParametersList.Count && !reached.Exists(shown => shown.Abstract.IndexersList.Exists(member =>
                    SlotSignatures.Answers(member, own, shown.Substitution, link.Substitution, interner: null)))));
    }

    private static Method? Answer(ConcreteType type, Method selected, TypeSubstitution substitution)
    {
        return QualifiedCall.Answering(type, selected)
            ?? ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, selected.SourceDeclaration ?? selected, substitution, ConformanceAnalyzer.Fillers(type).ToList(), mappings: null, interner: null)?.Member;
    }

    private static (ConcreteType Type, List<(IMistType Type, AbstractType Abstract, TypeSubstitution Substitution)> Reached, TypeSubstitution Substitution)? Reached(Method selected)
    {
        if(DefaultMemberDuplication.Written is not var (type, entry) || QualifiedAnswers.SlotOwner(selected) is not { } owner)
        {
            return null;
        }

        var reached = ConformanceAnalyzer.ReachedTypes([entry.Closing], interner: null, type).ToList();
        return reached.Find(each => ReferenceEquals(each.Abstract, owner)) is { Substitution: { } substitution } ? (type, reached, substitution) : null;
    }

    private static IEnumerable<(Method Method, TypeSubstitution Substitution)> Methods(ConcreteType type)
    {
        foreach(var link in ConformanceAnalyzer.ReceiverChain(type))
        {
            foreach(var method in link.Type.MethodsList.Where(method => method.ImplementedClosing is null))
            {
                yield return (method, link.Substitution);
            }

            foreach(var reached in ConformanceAnalyzer.ReachedTypes(link.Type.BaseAbstractTypes, interner: null, link.Type, link.Substitution))
            {
                foreach(var method in reached.Abstract.MethodsList.Where(method => method is { Body: not null, Modifiers.IsStatic: false }))
                {
                    yield return (method, reached.Substitution);
                }
            }
        }
    }
}