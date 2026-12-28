using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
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
        var written = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var readBack = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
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

                case AssignmentExpression assignment:
                    foreach(var (target, _) in Deconstructions.Pairs(assignment))
                    {
                        _ = written.Add(target);

                        if(assignment.IsCoalescing)
                        {
                            _ = readBack.Add(target);
                        }
                    }

                    break;

                case CompoundAssignmentExpression compound:
                    _ = written.Add(compound.Target);
                    _ = readBack.Add(compound.Target);

                    RecordOperator(compound, frame);
                    break;

                case SwapExpression or ReplaceExpression:
                    foreach(var exchanged in Exchanges.Written(node))
                    {
                        _ = written.Add(exchanged);
                        _ = readBack.Add(exchanged);
                    }

                    break;

                case InvocationExpression { Method: { } callee } call:
                    Record(call.Node, call, callee, call.ContextTypes, frame);
                    foreach(var (_, drop) in ReleaseCalls.InheritedDropReleases(flowGraphs, call))
                    {
                        Record(call.Node, call, drop, ContextBinding.TypesOf(drop), frame);
                    }

                    break;

                case NewExpression { Constructor: { } constructor } allocation:
                    Record(allocation.Node, allocation, constructor, allocation.ContextTypes, frame);
                    break;

                case FunctionReferenceExpression reference:
                    Record(reference.Node, reference, reference.Method, reference.ContextTypes, frame);
                    break;

                case ForEachStatement loop:
                    foreach(var (called, _) in new IterationCalls(loop).Calls())
                    {
                        Record(loop.Collection.Node, loop.Collection, called, ContextBinding.TypesOf(called as Method), frame);
                    }

                    break;

                case ObjectInitializerAssignment { Add: { } add } element:
                    Record(element.Node, element.Value, add, ContextBinding.TypesOf(add), frame);
                    break;

                case ObjectInitializerAssignment { IsTargetFailed: false } element when AccessorSlot.Initialized(element)?.Setter is { } setter:
                    Record(element.Node, element.Value, setter, [], frame);
                    break;

                case Expression access when access is IndexExpression || AccessorSlot.Of(access).Property is not null:
                    foreach(var accessor in AccessorSlot.Of(access).Accessors(DirectionOf(access, written, readBack)))
                    {
                        Record(access.Node, access, accessor, [], frame);
                    }

                    if(access is IndexExpression index)
                    {
                        RecordReads(index.Node, index, new IndexCalls(index).Potential(), frame);
                    }

                    break;

                case PropertySubpattern part when PatternCalls.GetterOf(part)?.Getter is { } getter:
                    Record(part.Node, about: null, getter, [], frame);
                    break;

                case ListPattern list:
                    RecordReads(list.Node, about: null, PatternCalls.Of(list), frame);
                    break;

                case BinaryExpression or UnaryExpression or CastExpression or ImplicitConversionExpression:
                    RecordOperator((Expression)node, frame);
                    break;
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

    private void RecordOperator(Expression site, Frame frame)
    {
        if(AppliedOperator.Of(site) is { } applied)
        {
            var keys = applied.Method is CastOperator ? ContextBinding.TypesOf(applied.Method)
                : ContextBinding.TypesOf(applied.Method, type => applied.Closing.Apply(type, interner: null));
            Record(site.Node, site, applied.Method, keys, frame);
        }
    }

    private void RecordReads(SyntaxNode node, Expression? about, IEnumerable<object> members, Frame frame)
    {
        foreach(var member in members)
        {
            if(((object?)AccessorSlot.Read(member) ?? member as Method) is { } called)
            {
                Record(node, about, called, ContextBinding.TypesOf(called as Method), frame);
            }
        }
    }

    private static AccessDirection DirectionOf(Expression access, HashSet<Expression> written, HashSet<Expression> readBack)
    {
        if(!written.Contains(access) || StorageLocations.ReturnedReference(access) is not null)
        {
            return AccessDirection.Read;
        }

        return readBack.Contains(access) ? AccessDirection.ReadWrite : AccessDirection.Write;
    }

    private static IEnumerable<(Constructor From, Constructor Chained, IReadOnlyList<IMistType> Keys)> Chains(ConcreteType type)
    {
        var throughBase = TypeSubstitution.ForReceiver(type.BaseType as ConstructedType);

        foreach(var constructor in type.ConstructorsList)
        {
            if(!constructor.Modifiers.IsStatic && ConstructionCalls.ChainedOf(constructor) is Constructor chained)
            {
                var closing = constructor.ChainKind == ConstructorChainKind.This ? TypeSubstitution.Empty : throughBase;

                yield return (constructor, chained, ContextBinding.TypesOf(chained, key => closing.Apply(key, interner: null)));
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