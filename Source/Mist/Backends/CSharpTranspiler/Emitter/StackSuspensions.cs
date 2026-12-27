using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class StackSuspensions
{
    public static bool Refused(Model model, DiagnosticBag diagnostics)
    {
        var refused = false;
        foreach(var source in EmittedSources.Bodies(model))
        {
            var bodies = new List<object>();
            foreach(var (root, callable, suspends) in Asynchronous(source))
            {
                if(SignatureRefused(callable, diagnostics))
                {
                    refused = true;
                }
                else if(suspends && HoldsStackValue(root))
                {
                    bodies.Add(root);
                }
            }

            if(bodies.Count == 0)
            {
                continue;
            }

            using var lifetimes = LifetimeLowering.Enter(LocalLifetimes.Plan(EmissionFlow.Graphs, source.Root, member: source.Member));
            foreach(var body in bodies)
            {
                refused |= BodyRefused(body, diagnostics);
            }
        }

        foreach(var type in EmittedSources.Types(model).OfType<StructType>().Where(type => type.IsRef))
        {
            refused |= DefaultRefused(type, diagnostics) | InheritedRefused(type, diagnostics);
        }

        return refused;
    }

    private static bool DefaultRefused(StructType type, DiagnosticBag diagnostics)
    {
        var defaults = DefaultMemberDuplication.For(type, type.MethodsList).FindAll(restated => !restated.Unreached).Select(restated => restated.Method)
            .Where(method => AsyncPromotion.EmitsAsync(method) && !AsyncStructReceiver.RequiresLocation(method, type)).Distinct().ToList();
        foreach(var method in defaults)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.StackValueAcrossAwait, type.DeclarationNode ?? method.DeclarationNode ?? method.Body!.Node, null,
                new NameValue($"'{type.Name}'"), new EnumValue($"it is the receiver of the default '{method.Name}', which awaits"));
        }

        return defaults.Count > 0;
    }

    private static bool InheritedRefused(StructType type, DiagnosticBag diagnostics)
    {
        // A base that is a ref struct itself answers for every member it declares or absorbs.
        if(type.BaseType is null || RefStructs.Is(type.BaseType))
        {
            return false;
        }

        var flattened = new StructFlattener(new DiagnosticBag()).Flatten(type);
        var methods = flattened.Methods.Where(method => !ReferenceEquals(method.DeclaringType, type) && !method.Modifiers.IsStatic
            && AsyncPromotion.EmitsAsync(method) && AsyncStructReceiver.DeclarationRefusal(method, type) is null);
        var properties = flattened.Properties.Where(property => !type.PropertiesList.Contains(property) && !property.Modifiers.IsStatic
            && (AsyncPromotion.IsPromoted(property.Getter) || AsyncPromotion.IsPromoted(property.Setter)));
        var inherited = methods.Select(method => $"method '{method.Name}'").Concat(properties.Select(property => $"property '{property.Name}'")).ToList();
        foreach(var member in inherited)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.StackValueAcrossAwait, type.DeclarationNode!, null,
                new NameValue($"'{type.Name}'"), new EnumValue($"it is the receiver of the inherited {member}, which awaits"));
        }

        return inherited.Count > 0;
    }

    private static IEnumerable<(object Root, object? Callable, bool Suspends)> Asynchronous(SourceRoot source)
    {
        var emitted = source.Member switch
        {
            Property property => AsyncPromotion.IsPromoted(AsyncAccessors.Owning(source.Root, property.Getter, property.Setter)),
            Indexer indexer => AsyncPromotion.IsPromoted(AsyncAccessors.Owning(source.Root, indexer.Getter, indexer.Setter)),
            Method method => AsyncPromotion.EmitsAsync(method),
            _ => false,
        };
        if(emitted)
        {
            yield return (source.Root, source.Member, true);
        }

        foreach(var (node, blocks) in BodyWalker.DescendantsAndSelf(source.Root, BlockingWaits.InMember(source.Member), BlockingWaits.Within))
        {
            switch(node)
            {
                case LocalFunctionStatement function when AsyncPromotion.EmitsAsync(function.Function):
                    yield return (function.Body, function.Function, true);
                    break;
                case LambdaExpression { IsAsync: true } lambda when((object?)lambda.Body ?? lambda.Result) is { } body:
                    yield return (body, lambda, TaskResult.Of(BodyEmitter.ResultTypeOf(lambda)) is not null);
                    break;
                case AsyncBlockExpression block when !blocks && AsyncPromotion.EmitsAsync(block):
                    yield return (block.Body, block, true);
                    break;
            }
        }
    }

    private static bool SignatureRefused(object? callable, DiagnosticBag diagnostics)
    {
        List<(SyntaxNode At, string Value, string Reason)> found = [];
        switch(callable)
        {
            case Method { Modifiers.IsRef: true, Body: { } body } returning and not (Constructor or Operator or CastOperator):
                AsyncMemberPosition.Refuse(FirstAwait(body) ?? returning.DeclarationNode ?? body.Node, "a method that returns by reference", diagnostics);
                return true;

            // These report the position that cannot suspend when they are emitted.
            case Constructor or Operator or CastOperator:
                break;

            case Method method:
                var declared = method.DeclarationNode ?? method.Body!.Node;
                if(method.DeclaringBlock is { ResolvedReceiverType: { } receiver } block && !method.Modifiers.IsStatic && RefStructs.Is(receiver))
                {
                    found.Add((declared, $"'{block.ReceiverParameterName}'", $"it is the receiver of '{method.Name}', which awaits"));
                }

                if(method.DeclaringType is StructType { IsRef: true } owner && !method.Modifiers.IsStatic
                    && AsyncStructReceiver.DeclarationRefusal(method, owner) is null)
                {
                    found.Add((declared, "'this'", $"it is the receiver of '{method.Name}', which awaits"));
                }

                found.AddRange(method.ParametersList.Where(parameter => !parameter.Modifier.IsRef && RefStructs.Is(parameter.Type))
                    .Select(parameter => (parameter.DeclarationNode ?? declared, $"'{parameter.Name}'",
                        $"it is a parameter of '{method.Name}', which awaits")));
                if(RefStructs.Is(TaskResult.Of(method.ReturnType) ?? method.ReturnType))
                {
                    found.Add((declared, $"the result of '{method.Name}'", $"'{method.Name}' awaits, so it returns the result in a task"));
                }

                break;

            case LambdaExpression lambda:
                found.AddRange(lambda.Parameters.Where(parameter => !parameter.IsRef && RefStructs.Is(parameter.Type))
                    .Select(parameter => (parameter.DeclarationNode ?? lambda.Node, $"'{parameter.Name}'", "it is a parameter of an async lambda")));
                if(TaskResult.Of(BodyEmitter.ResultTypeOf(lambda)) is { } result && RefStructs.Is(result))
                {
                    found.Add((lambda.Node, "the result of this lambda", "an async lambda returns its result in a task"));
                }

                break;
        }

        foreach(var (at, value, reason) in found)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.StackValueAcrossAwait, at, null, new NameValue(value), new EnumValue(reason));
        }

        return found.Count > 0;
    }

    private static SyntaxNode? FirstAwait(Block body)
    {
        return AsyncCallGraph.OwnNodes(body).Select(node => BodyEmitter.EvaluatedAwait(node, awaitsConditionalTasks: true)?.Node)
            .OfType<SyntaxNode>().MinBy(node => node.Span.Start);
    }

    private static bool HoldsStackValue(object root)
    {
        return AsyncCallGraph.OwnNodes(root).Any(node => (node is Expression expression && RefStructs.Is(expression.Type))
                || (node is ForEachStatement loop && StackSuspensionFlow.Iterates(loop)))
            || Locals(root).Any();
    }

    private static IEnumerable<LocalVariable> Locals(object root)
    {
        return AsyncCallGraph.OwnNodes(root).SelectMany(node => node switch
        {
            LocalDeclarationStatement declaration => [declaration.Local],
            ForEachStatement loop => [loop.Variable],
            TupleDeconstructionStatement tuple => tuple.Targets,
            Pattern { Binding: { } binding } => [binding],
            _ => (IEnumerable<LocalVariable>)[],
        }).Where(local => !local.IsRef && RefStructs.Is(local.Type)).Distinct<LocalVariable>(ReferenceEqualityComparer.Instance);
    }

    private static bool BodyRefused(object root, DiagnosticBag diagnostics)
    {
        var graph = EmissionFlow.Graphs.GraphOf(root);
        var exits = PatternSuspensions.AwaitingExits(graph, LifetimeLowering.Active);
        var deferred = BodyEmitter.DeferredAwaits(AsyncCallGraph.OwnNodes(root));
        var locals = Locals(root).ToList();
        var flow = new StackSuspensionFlow(locals, new LocalAssignmentSlots(locals, root), awaits, deferred, root as Expression);
        var found = new Dictionary<object, (SyntaxNode At, string Value, string Reason)>(ReferenceEqualityComparer.Instance);

        var solution = FlowSolution<StackSuspensionFlow.State>.Solve(graph, flow, StackSuspensionFlow.Entry);
        var emitted = SuspendedExits.RunningOn(graph, solution, flow);
        if(!ReferenceEquals(emitted, graph))
        {
            solution = FlowSolution<StackSuspensionFlow.State>.Solve(emitted, flow, StackSuspensionFlow.Entry);
        }

        solution.Replay((state, step) =>
        {
            foreach(var read in flow.LostReads(state, step))
            {
                record(LocalStoragePath.Of(read)!.Local, read.Node, $"'{LocalStoragePath.Of(read)!.Local.Name}'", "it is read after the await");
            }

            foreach(var operand in StackSuspensionFlow.LostOperands(state, step))
            {
                record((operand as LocalReferenceExpression)?.Local ?? (object)operand, operand.Node,
                    operand is StackallocExpression ? "this stackalloc span" : EscapeAnalyzer.Describe(operand),
                    step.Node is ForEachStatement ? "the loop that iterates it awaits" : "it is evaluated before the await and used after it");
            }

            foreach(var temporary in flow.LostTemporaries(state, step))
            {
                record(temporary, temporary.Node, $"this '{TypeDisplay.Mist(temporary.Type)}'",
                    "it ends with the expression that makes it, after the await; store what it is read for in a local first");
            }

            if(step is { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declared } && ReferenceEquals(step.Variable, declared.Local))
            {
                foreach(var argument in BodyEmitter.StackOnlyArguments(declared, kept: true))
                {
                    record(argument, argument.Node, EscapeAnalyzer.Describe(argument), $"'{declared.Local.Name}' may keep it until its scope ends");
                }
            }

            if(step is { Kind: FlowStepKind.Leave, Node: Block block })
            {
                foreach(var declaration in Released(block, state, step, flow))
                {
                    record(declaration.Local, declaration.Local.DeclarationNode ?? declaration.Initializer?.Node ?? block.Node,
                        $"'{declaration.Local.Name}'", "its scope releases it after the await");
                }

                foreach(var receiver in block.Statements.SelectMany(statement => FreshReceivers.In(EmissionFlow.Graphs, statement)).Where(receiver => state.Lost.Contains(receiver)))
                {
                    record(receiver, receiver.Node, $"this '{TypeDisplay.Mist(receiver.Type)}'", "its scope releases it after the await");
                }
            }
        });

        foreach(var temporary in AsyncCallGraph.OwnNodes(root).OfType<Statement>().SelectMany(BodyEmitter.HeldAroundLoop))
        {
            record(temporary, temporary.Node, $"this '{TypeDisplay.Mist(temporary.Type)}'", "the loop that tests it awaits; store what it is read for in a local first");
        }

        foreach(var (at, value, reason) in found.Values.OrderBy(conflict => conflict.At.Span.Start))
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.StackValueAcrossAwait, at, null, new NameValue(value), new EnumValue(reason));
        }

        return found.Count > 0;

        bool awaits(FlowStep step)
        {
            return exits.Contains(step) || BodyEmitter.LoweredAwait(step)
                || (step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && TaskResult.Dropped(expression) is not null);
        }

        void record(object key, SyntaxNode at, string value, string reason)
        {
            if(!found.TryGetValue(key, out var earlier) || at.Span.Start < earlier.At.Span.Start)
            {
                found[key] = (at, value, reason);
            }
        }
    }

    private static IEnumerable<LocalDeclarationStatement> Released(
        Block block, StackSuspensionFlow.State state, FlowStep step, StackSuspensionFlow flow)
    {
        var completing = flow.Completing(state, step).ToHashSet(ReferenceEqualityComparer.Instance);
        for(var index = 0; index < block.Statements.Count; index++)
        {
            if(block.Statements[index] is LocalDeclarationStatement declaration && RefStructs.Is(declaration.Local.Type)
                && LifetimeLowering.ReleaseOf(declaration, [.. block.Statements.Skip(index + 1)]) is not LifetimeRelease.None
                && (flow.IsLost(state, new LocalStoragePath(declaration.Local)) || block.Statements.Skip(index + 1).Any(completing.Contains)))
            {
                yield return declaration;
            }
        }
    }
}