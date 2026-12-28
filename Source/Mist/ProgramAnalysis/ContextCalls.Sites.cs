using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Read assignment direction before visiting its children to record the correct accessors.
/// Scope cleanup follows <see cref="PurityJudge.ExitDrops"/>.
/// </summary>
internal sealed partial class ContextCalls
{
    private void Walk(SourceRoot root, Frame entered)
    {
        var pending = new Stack<(object Node, Frame Frame)>();
        var scopes = new List<(object Scope, Frame Frame)> { (root.Root, entered) };
        var declared = new Dictionary<LocalDeclarationStatement, Frame>(ReferenceEqualityComparer.Instance);
        var accesses = new SourceAccesses();
        pending.Push((root.Root, entered));

        while(pending.TryPop(out var visit))
        {
            var (node, frame) = visit;

            switch(node)
            {
                case WithBlockStatement scope:
                    if(!tiers.IsView(flowGraphs, scope))
                    {
                        Drop(scope.Value, frame);
                    }

                    pending.Push((scope.Body, frame with { Held = new ContextHeld(scope.KeyType, frame.Held) }));
                    pending.Push((scope.Value, frame));
                    continue;

                case LocalFunctionStatement function:
                    _ = local.Add(function.Function);
                    var inner = frame with { Within = function.Function };
                    scopes.Add((function, inner));
                    pending.Push((function.Body, inner));
                    continue;

                case LambdaExpression lambda:
                    scopes.Add((lambda, frame));
                    break;

                case AsyncBlockExpression block:
                    scopes.Add((block.Body, frame));
                    break;

                case LocalDeclarationStatement declaration:
                    declared[declaration] = frame;
                    break;
            }

            var use = accesses.Named(node);
            accesses.Include(use);
            foreach(var call in use.PotentialCalls(flowGraphs))
            {
                Record(call.At, call.About, call.Callee, call.Keys, frame);
            }

            if(use.Deferred is { } reference)
            {
                Record(reference.Node, reference, reference.Method, reference.ContextTypes, frame);
            }

            foreach(var child in BodyWalker.ChildrenOf(node).Reverse())
            {
                pending.Push((child, frame));
            }
        }

        foreach(var (scope, frame) in scopes)
        {
            foreach(var exit in PurityJudge.ExitDrops(flowGraphs, scope, root.Member))
            {
                Record(exit.At, about: null, exit.Drop, ContextBinding.TypesOf(exit.Drop), exit.Declaration is { } declaration ? declared.GetValueOrDefault(declaration, frame) : frame);
            }
        }
    }

    private void Drop(Expression value, Frame frame)
    {
        foreach(var (drop, _) in ReleaseCalls.Drops(flowGraphs.Clones, value.Type, awaitable: false))
        {
            Record(value.Node, value, drop, ContextBinding.TypesOf(drop), frame);
        }
    }

    private static IEnumerable<(Constructor From, Constructor Chained, IReadOnlyList<IMistType> Keys)> Chains(ConcreteType type)
    {
        foreach(var constructor in type.ConstructorsList)
        {
            if(!constructor.Modifiers.IsStatic && ConstructionCalls.ChainedOf(constructor) is Constructor chained)
            {
                yield return (constructor, chained, ConstructionCalls.ChainContextTypes(constructor, chained));
            }
        }
    }

    public static IEnumerable<(AbstractType Abstract, Method Slot, ConformanceAnswers.MethodAnswer Answer, SyntaxNode? At)> Answers(CloneDerivation clones,
        ConcreteType concrete, TypeInterner interner)
    {
        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();

        foreach(var (closing, abstractType, substitution, mappings, at) in Reaches(concrete, interner))
        {
            foreach(var slot in abstractType.MethodsList.Where(method => !method.Modifiers.IsStatic))
            {
                if(ConformanceAnswers.Method(clones, slot, substitution, fillers, mappings, interner, closing: closing, conformer: concrete) is { } answer)
                {
                    yield return (abstractType, slot, answer, at);
                }
            }
        }
    }

    public static IEnumerable<(AbstractType Abstract, PropertyAccessor Slot, PropertyAccessor Answering)> AccessorAnswers(CloneDerivation clones,
        ConcreteType concrete, TypeInterner interner)
    {
        foreach(var (abstractType, slot, member) in PropertyAnswers(clones, concrete, interner))
        {
            foreach(var (answered, answering) in Paired(slot.Getter, slot.Setter, member.Getter, member.Setter))
            {
                yield return (abstractType, answered, answering);
            }
        }
    }

    public static IEnumerable<(AbstractType Abstract, SlotMember Slot, SlotMember Member)> PropertyAnswers(CloneDerivation clones, ConcreteType concrete, TypeInterner interner)
    {
        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();

        foreach(var (closing, abstractType, substitution, mappings, _) in Reaches(concrete, interner))
        {
            foreach(var slot in abstractType.PropertiesList.Where(property => !property.Modifiers.IsStatic))
            {
                if(ConformanceAnswers.Property(clones, slot, substitution, fillers, mappings, interner, concrete, closing)?.Member is { } property)
                {
                    yield return (abstractType, new SlotMember(slot), new SlotMember(property));
                }
            }

            foreach(var slot in abstractType.IndexersList.Where(indexer => !indexer.Modifiers.IsStatic))
            {
                if(ConformanceAnswers.Indexer(slot, substitution, fillers, interner) is { } indexer)
                {
                    yield return (abstractType, new SlotMember(slot), new SlotMember(indexer));
                }
            }
        }
    }

    private static IEnumerable<(PropertyAccessor Slot, PropertyAccessor Answering)> Paired(
        PropertyAccessor? slotGetter, PropertyAccessor? slotSetter, PropertyAccessor? getter, PropertyAccessor? setter)
    {
        if(slotGetter is not null && getter is not null)
        {
            yield return (slotGetter, getter);
        }

        if(slotSetter is not null && setter is not null)
        {
            yield return (slotSetter, setter);
        }
    }

    internal static IEnumerable<(IMistType Closing, AbstractType Abstract, TypeSubstitution Substitution, ConformanceDeclaration? Mappings, SyntaxNode? At)> Reaches(
        ConcreteType concrete, TypeInterner interner)
    {
        var reaches = concrete.BaseAbstractTypes.Select(named => (Named: (IMistType)named, Mappings: (ConformanceDeclaration?)null))
            .Concat(concrete.ConformancesList.Select(conformance => (Named: conformance.AbstractType, Mappings: (ConformanceDeclaration?)conformance)));

        foreach(var (named, mappings) in reaches)
        {
            foreach(var (closing, abstractType, substitution) in ConformanceAnalyzer.ReachedTypes([named], interner, concrete))
            {
                yield return (closing, abstractType, substitution, mappings, mappings?.DeclarationNode ?? concrete.DeclarationNode);
            }
        }
    }
}