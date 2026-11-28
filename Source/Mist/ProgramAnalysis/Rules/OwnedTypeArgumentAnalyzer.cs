using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Feeds <see cref="OwnedTypeArguments"/> every instantiation the program makes: written and inferred closings,
/// an extension block closed by its receiver, an associated type filled by an implementer, an array or function
/// type written once where it is written, and the containers an expression builds without writing them -- a
/// literal with no written target, an array creation, a stack buffer, an untargeted lambda's result and the task
/// of an async block, functor or lambda whose result no written type gave.
/// </summary>
internal sealed class OwnedTypeArgumentAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var reported = new HashSet<(SyntaxNode, object, string)>();
        var expanded = new HashSet<(SyntaxNode, object)>();
        var closures = context.Model.ConstructorConstraintClosures;
        var cloned = new Dictionary<TypeParameter, ConcreteType>();

        foreach(var clone in context.Program.Types.OfType<ConcreteType>().Where(type => type.CloneSourceType is not null))
        {
            clone.TypeParametersList.ForEach(parameter => cloned.TryAdd(parameter, clone));
        }

        foreach(var closing in closures.Closings.Concat(closures.OpenClosings).Concat(BlockClosings(context)).Concat(SlotFillings(context)))
        {
            if(closing.Argument is ErrorType || !context.IsInSource(closing.Node))
            {
                continue;
            }

            if(OwnedTypes.IsPlaceholder(closing.Parameter))
            {
                var definition = cloned.TryGetValue(closing.Parameter, out var clone) ? clone : (IHasTypeParameters)closing.Parameter.DeclaringType!;

                if(expanded.Add((closing.Node, definition)))
                {
                    foreach(var refusal in OwnedTypeArguments.Expansion(definition, closing, clones))
                    {
                        Report(context, reported, closing.Node, definition, refusal);
                    }
                }

                continue;
            }

            foreach(var argument in OwnedTypeArguments.Elements(closing.Parameter, closing.Argument))
            {
                if(OwnedTypeArguments.Slot(closing, argument, clones) is { } refusal)
                {
                    Report(context, reported, closing.Node, closing.Parameter, refusal);
                }
            }
        }

        foreach(var application in context.Model.CompositeApplications.Where(application => !application.ThroughAlias))
        {
            var parts = application.Kind switch
            {
                CompositeKind.Array => [(application.Parts[0], ElementPosition.ArrayElement)],
                CompositeKind.Function => application.Parts.Select((part, i) => (part, i == application.Parts.Count - 1 ? ElementPosition.FunctionResult : ElementPosition.FunctionParameter)),
                _ => [],
            };

            foreach(var (part, position) in parts)
            {
                Element(context, reported, application.Node, part, position, []);
            }
        }

        foreach(var node in context.Nodes)
        {
            Judge(context, reported, node);
        }
    }

    private static void Judge(AnalysisContext context, HashSet<(SyntaxNode, object, string)> reported, object node)
    {
        switch(node)
        {
            case ArrayLiteralExpression { IsTargetTyped: false } literal:
                Element(context, reported, literal.Node, literal.ElementType, ElementPosition.ArrayElement, [literal]);
                break;

            case ArrayCreationExpression creation:
                Element(context, reported, creation.Node, creation.ElementType, ElementPosition.ArrayElement, [creation]);
                break;

            case StackallocExpression buffer:
                Element(context, reported, buffer.Node, buffer.ElementType, ElementPosition.StackElement, [buffer]);
                break;

            case LambdaExpression { Type: IFunctionType function } lambda:
                if(lambda.IsAsync && (!lambda.IsTargetTyped || lambda.ResultInferred) && !AsyncResults.Refuses(lambda, context.Model.Clones))
                {
                    TaskResult(context, reported, lambda, function.ReturnType);
                }
                else if(!lambda.IsAsync && !lambda.IsTargetTyped)
                {
                    Element(context, reported, lambda.Node, function.ReturnType, ElementPosition.FunctionResult, [lambda]);
                }

                break;

            case AsyncBlockExpression { IsTargetTyped: false } block when !AsyncResults.Refuses(block, context.Model.Clones):
                TaskResult(context, reported, block, block.Type);
                break;

            case AsyncExpression { IsLift: true, IsTargetTyped: false } lift:
                TaskResult(context, reported, lift, lift.Type);
                break;
        }
    }

    private static void TaskResult(AnalysisContext context, HashSet<(SyntaxNode, object, string)> reported, Expression at, IMistType task)
    {
        if(task is ConstructedType { Definition: IHasTypeParameters { TypeParametersList: [var parameter] } definition, TypeArguments: [var result] }
            && TaskResultOf(definition) && context.IsInSource(at.Node)
            && OwnedTypeArguments.Slot(new TypeArgumentClosing(parameter, result, at.Node, TypeSubstitution.Empty), result, context.Model.Clones) is { } refusal)
        {
            Report(context, reported, at.Node, parameter, refusal, [at]);
        }
    }

    private static bool TaskResultOf(IHasTypeParameters definition)
    {
        var name = ((IMistType)definition).FullyQualifiedName;
        return name == WellKnownTypes.TaskGeneric.FullyQualifiedName || name == WellKnownTypes.ValueTaskGeneric.FullyQualifiedName;
    }

    private static void Element(
        AnalysisContext context, HashSet<(SyntaxNode, object, string)> reported, SyntaxNode at, IMistType element, ElementPosition position, IReadOnlyList<Expression> about)
    {
        if(context.IsInSource(at) && OwnedTypeArguments.Element(element, position, context.Model.Clones) is { } refusal)
        {
            Report(context, reported, at, position, refusal, about);
        }
    }

    private static void Report(
        AnalysisContext context, HashSet<(SyntaxNode, object, string)> reported, SyntaxNode at, object slot, TypeArgumentRefusal refusal, IReadOnlyList<Expression>? about = null)
    {
        if(reported.Add((at, slot, string.Join("|", refusal.Args.Select(argument => argument.ToString())))))
        {
            context.Report(refusal.Descriptor, at, about ?? [], refusal.Args);
        }
    }

    private static IEnumerable<TypeArgumentClosing> BlockClosings(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            if(node is InvocationExpression { Method: { ClosedBlock: { } block, BlockClosing: var closing } } call)
            {
                foreach(var parameter in block.TypeParametersList)
                {
                    yield return new TypeArgumentClosing(parameter, closing.Apply(parameter, interner: null), call.Node, closing);
                }
            }
        }
    }

    private static IEnumerable<TypeArgumentClosing> SlotFillings(AnalysisContext context)
    {
        foreach(var implementer in context.Types.OfType<ConcreteType>())
        {
            if(Declarations.NodeOf(implementer) is not { } at)
            {
                continue;
            }

            foreach(var abstractType in TypeSlots.Reached(implementer).Select(reached => (reached as ConstructedType)?.Definition ?? reached).OfType<AbstractType>())
            {
                foreach(var slot in abstractType.TypeSlotsList.Where(slot => slot.TypeParametersList.Count == 0))
                {
                    if(TypeSlots.Filler(slot, implementer) is { } filler and not TypeAlias)
                    {
                        yield return new TypeArgumentClosing(slot, filler, at, TypeSubstitution.Empty, Site: ClosingSite.ImplementsList, Subject: implementer);
                    }
                }
            }
        }
    }
}