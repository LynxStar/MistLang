using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class OwnedTypeArgumentAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var reported = new HashSet<(SyntaxNode, object, MistDiagnostic, string)>();
        var expanded = new HashSet<(SyntaxNode, IHasTypeParameters, TypeSubstitution)>();
        var closures = context.Model.ConstructorConstraintClosures;
        var cloned = new Dictionary<TypeParameter, ConcreteType>();

        foreach(var clone in context.Program.Types.OfType<ConcreteType>().Where(type => type.CloneSourceType is not null))
        {
            foreach(var parameter in clone.TypeParametersList)
            {
                _ = cloned.TryAdd(parameter, clone);
            }
        }

        foreach(var closing in closures.Closings.Concat(closures.OpenClosings).Concat(SlotFillings(context)))
        {
            if(!context.IsInSource(closing.Node))
            {
                continue;
            }

            if(OwnedTypes.IsPlaceholder(closing.Parameter))
            {
                var definition = cloned.TryGetValue(closing.Parameter, out var clone) ? clone : (IHasTypeParameters)closing.Parameter.DeclaringType!;

                if(expanded.Add((closing.Node, definition, closing.Closing)))
                {
                    foreach(var refusal in OwnedTypeArguments.Expansion(definition, closing, clones))
                    {
                        Report(context, reported, closing.Node, definition, refusal);
                    }
                }

                continue;
            }

            JudgeSlot(context, reported, closing, []);
        }

        foreach(var closing in context.Model.TypeClosings)
        {
            if(closing is not { Definition: TypeAlias { TypeParametersList.Count: 0 } alias, Enclosing: { } enclosing })
            {
                continue;
            }

            var substitution = TypeSubstitution.ForReceiver(enclosing);

            foreach(var refusal in OwnedTypeArguments.Expansion(alias, substitution, closing.Site, closing.Subject, clones))
            {
                Report(context, reported, closing.Node, alias, refusal);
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

        foreach(var expression in context.Nodes.OfType<Expression>())
        {
            Judge(context, reported, expression);
        }

        JudgeClosedArrays(context, reported);
    }

    private static void JudgeClosedArrays(AnalysisContext context, HashSet<(SyntaxNode, object, MistDiagnostic, string)> reported)
    {
        var clones = context.Model.Clones;
        var position = ElementPosition.ArrayElement;
        var diagnostic = ProgramAnalysisDiagnostics.ArrayElementDiscipline;
        var identities = new ClosingIdentity();
        // A later method closing may revisit an element already exposed by closing its enclosing declaration.
        var partialClosings = new Dictionary<(Scope Scope, int OpenElement, int ClosedElement), List<ArrayClosing>>();
        foreach(var use in context.Model.ClosedTypes)
        {
            if(use is not
                {
                    Derived: true,
                    Type: ConstructedType { TypeArguments: [var element, ..] } closed,
                    Open: ConstructedType { TypeArguments: [var openElement, ..] } open,
                }
                || !ReferenceEquals(open.Definition, closed.Definition)
                || !OwnedTypeArguments.IsArray(closed.Definition))
            {
                continue;
            }

            if(OwnedTypeArguments.Element(element, position, clones) is not { } refusal || refusal.Descriptor != diagnostic
                || use.Forms.Any(form => form is ConstructedType { TypeArguments: [var earlierElement, ..] }
                    && OwnedTypeArguments.Element(earlierElement, position, clones)?.Descriptor == diagnostic))
            {
                continue;
            }

            if(use is { DeclarationScope: { } scope, ArrayClosing: { } closing })
            {
                var key = (scope, identities.Of(openElement), identities.Of(element));
                var earlier = partialClosings.GetValueOrDefault(key);
                if(earlier is not null && earlier.Exists(partial => partial.Unbound.Overlaps(closing.Bindings.Keys)
                    && partial.Bindings.All(pair => closing.Bindings.TryGetValue(pair.Key, out var argument) && identities.Same(pair.Value, argument))))
                {
                    continue;
                }

                if(closing.Unbound.Count > 0)
                {
                    if(earlier is null)
                    {
                        earlier = [];
                        partialClosings.Add(key, earlier);
                    }

                    earlier.Add(closing);
                }
            }

            Report(context, reported, use.Node, position, refusal);
        }
    }

    private static void JudgeSlot(
        AnalysisContext context, HashSet<(SyntaxNode, object, MistDiagnostic, string)> reported, TypeArgumentClosing closing, IReadOnlyList<Expression> about)
    {
        foreach(var argument in OwnedTypeArguments.Elements(closing.Parameter, closing.Argument))
        {
            if(OwnedTypeArguments.Slot(closing, argument, context.Model.Clones) is { } refusal)
            {
                Report(context, reported, closing.Node, closing.Parameter, refusal, about);
            }
        }
    }

    private static void Judge(AnalysisContext context, HashSet<(SyntaxNode, object, MistDiagnostic, string)> reported, Expression expression)
    {
        switch(expression)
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
                if(!lambda.IsTargetTyped)
                {
                    foreach(var (part, position) in OwnedTypeArguments.Parts(function))
                    {
                        Element(context, reported, lambda.Node, part, position, [lambda]);
                    }
                }

                if(lambda.IsAsync && (!lambda.IsTargetTyped || lambda.ResultInferred))
                {
                    TaskResult(context, reported, lambda, function.ReturnType);
                }

                break;

            case AsyncBlockExpression { IsTargetTyped: false } block:
                TaskResult(context, reported, block, block.Type);
                break;

            case AsyncExpression { IsLift: true, IsTargetTyped: false } lift:
                TaskResult(context, reported, lift, lift.Type);
                break;

            case InvocationExpression { Method: { ClosedBlock: { } block, BlockClosing: var closing } } call:
                JudgeBlockClosing(context, reported, block, closing, call);
                break;

            case FunctionReferenceExpression { Method: { ClosedBlock: { } block, BlockClosing: var closing } } reference:
                JudgeBlockClosing(context, reported, block, closing, reference);
                break;

            case ExtensionPropertyAccessExpression { Block: { } block, BlockClosing: { } closing } access:
                JudgeBlockClosing(context, reported, block, closing, access);
                break;
        }
    }

    private static void JudgeBlockClosing(
        AnalysisContext context, HashSet<(SyntaxNode, object, MistDiagnostic, string)> reported, ExtensionBlock block, TypeSubstitution closing,
        Expression expression)
    {
        if(!context.IsInSource(expression.Node))
        {
            return;
        }

        foreach(var parameter in block.TypeParametersList)
        {
            var argument = closing.Apply(parameter, interner: null);
            JudgeSlot(context, reported, new TypeArgumentClosing(parameter, argument, expression.Node, closing), [expression]);
        }
    }

    private static void TaskResult(AnalysisContext context, HashSet<(SyntaxNode, object, MistDiagnostic, string)> reported, Expression at, IMistType task)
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
        AnalysisContext context, HashSet<(SyntaxNode, object, MistDiagnostic, string)> reported, SyntaxNode at, IMistType element, ElementPosition position, IReadOnlyList<Expression> about)
    {
        if(context.IsInSource(at) && OwnedTypeArguments.Element(element, position, context.Model.Clones) is { } refusal)
        {
            Report(context, reported, at, position, refusal, about);
        }
    }

    private static void Report(
        AnalysisContext context, HashSet<(SyntaxNode, object, MistDiagnostic, string)> reported, SyntaxNode at, object slot, TypeArgumentRefusal refusal, IReadOnlyList<Expression>? about = null)
    {
        var reportedSlot = refusal.Descriptor == ProgramAnalysisDiagnostics.ArrayElementDiscipline ? ElementPosition.ArrayElement : slot;
        if(reported.Add((at, reportedSlot, refusal.Descriptor, string.Join("|", refusal.Args.Select(argument => argument.ToString())))))
        {
            context.Report(refusal.Descriptor, at, about ?? [], refusal.Args);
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