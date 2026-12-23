using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncReceiverWrites
{
    public static bool Of(StructType receiver, MemberModifiers modifiers, object? body, bool followsRebinds = true)
    {
        return !receiver.IsReadonly && !modifiers.IsStatic && !modifiers.IsReadonly && body is not null
            && new Writes(null, [], receiver, followsRebinds).In(body);
    }

    private sealed class Writes(Parameter? parameter, HashSet<(object, Parameter?, StructType?)> visited, StructType? conformer, bool followsRebinds)
    {
        private readonly HashSet<LocalVariable> aliases = [];
        private readonly HashSet<LocalReferenceExpression> rebound = new(ReferenceEqualityComparer.Instance);

        public bool In(object root)
        {
            if(!visited.Add((root, parameter, conformer)))
            {
                return false;
            }

            var nodes = PurityJudge.ScopeNodes(root).ToList();
            FindAliases(root, nodes);
            foreach(var node in nodes)
            {
                switch(node)
                {
                    case LambdaExpression lambda when(lambda.Body ?? (object?)lambda.Result) is { } body && In(body):
                    case AsyncBlockExpression block when In(block.Body):
                    case InvocationExpression { Method: { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false, Body: { } localBody } } when In(localBody):
                    case FunctionReferenceExpression { Method: { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false, Body: { } capturedBody } } when In(capturedBody):
                    case AssignmentExpression assignment when Deconstructions.Pairs(assignment).Any(pair => Stores(pair.Target)):
                    case CompoundAssignmentExpression compound when Stores(compound.Target):
                    case SwapExpression or ReplaceExpression when Exchanges.Written(node).Any(Stores):
                    case PropertyReferenceExpression { Property: { Modifiers.IsStatic: false } property } when parameter is null && Reads(property):
                    case MemberAccessExpression { Member: PropertyResult { Property: var reached }, Receiver: var holder } when Through(holder) && On(holder).Reads(reached):
                    case ExtensionPropertyAccessExpression extended when Through(extended.Receiver) && StructReceivers.ByLocation(extended.Property):
                    case IndexExpression index when Through(index.Receiver) && On(index.Receiver).Reads(index):
                    case IsPatternExpression match when Through(match.Scrutinee) && On(match.Scrutinee).PatternReads(match.Pattern):
                    case SwitchExpression selection when Through(selection.Scrutinee) && selection.Arms.Any(arm => On(selection.Scrutinee).PatternReads(arm.Pattern)):
                    case NewExpression created when Passes(created.Arguments, created.Constructor?.ParametersList, created.Constructor):
                    case InvocationExpression call when Passes(call.Arguments, call.Parameters, call.Method) || (OnReceiver(call) && On(Operands.ReceiverOf(call)).Calls(call.Method!)):
                    case ForEachStatement { GetEnumerator: { } get } loop when Through(loop.Collection) && On(loop.Collection).Calls(get):
                        return true;
                }
            }

            return false;
        }

        private void FindAliases(object root, List<object> nodes)
        {
            var rebinds = nodes.OfType<RefRebindStatement>().Where(rebind => followsRebinds && rebind.Local is { IsReadonly: false }).ToList();
            int known;
            do
            {
                known = rebound.Count;
                foreach(var node in nodes)
                {
                    switch(node)
                    {
                        case LocalDeclarationStatement { Local: var local, Initializer: { } initial } when Location(initial)
                            && (local.IsRef || (LocalTiers.Current.Located(local) && LocalTiers.Current.IsLoan(local))):
                            _ = aliases.Add(local);
                            break;
                        case WithBlockStatement { Binding: { } binding, Value: var value } when Location(value) && LendingConvention.LocatedStruct(binding.Type):
                            _ = aliases.Add(binding);
                            break;
                    }
                }

                var reaching = rebinds.Where(rebind => Location(rebind.Source)).ToHashSet();
                if(reaching.Count == 0)
                {
                    return;
                }

                FlowSolution<ImmutableHashSet<LocalVariable>>.Solve(FlowGraphs.Shared.GraphOf(root), new Rebinding(reaching), []).Replay((bound, step) =>
                {
                    if(!bound.IsEmpty && step.Node is Expression expression)
                    {
                        rebound.UnionWith(BodyWalker.DescendantsAndSelf(expression).OfType<LocalReferenceExpression>().Where(use => bound.Contains(use.Local)));
                    }
                });
            }
            while(rebound.Count != known);
        }

        private bool Location(Expression value)
        {
            return Operands.Unwrapped(value) switch
            {
                ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false }
                    or BackingFieldReferenceExpression { Property.Modifiers.IsStatic: false } => parameter is null,
                LocalReferenceExpression { Local: var local } use =>
                    (parameter is not null && ReferenceEquals(local.Parameter, parameter)) || aliases.Contains(local) || rebound.Contains(use),
                MemberAccessExpression { Receiver: var receiver, Member: not PropertyResult } => Through(receiver),
                InvocationExpression { Signature.Modifiers.IsRef: true } call => OnReceiver(call) || call.Arguments.Any(Location),
                PropertyReferenceExpression { Property.Modifiers: { IsStatic: false, IsRef: true } } => parameter is null,
                MemberAccessExpression { Receiver: var receiver, Member: PropertyResult { Property.Modifiers.IsRef: true } } => Through(receiver),
                IndexExpression { Receiver: var receiver, Indexer.Modifiers.IsRef: true } => Through(receiver),
                SwitchExpression selection => selection.Arms.Any(arm => Location(arm.Result)),
                CoalesceExpression choice => Location(choice.Left) || Location(choice.Right),
                CloneExpression clone when CloneDemand.IsSkipped(clone) => Location(clone.Source),
                AssignmentExpression assignment => Location(assignment.Target),
                CompoundAssignmentExpression compound => Location(compound.Target),
                _ => false,
            };
        }

        private bool Through(Expression receiver)
        {
            return ((receiver is ThisExpression && conformer is not null) || !IsReference(receiver.Type)) && Location(receiver);
        }

        private bool IsReference(IMistType type)
        {
            // Without rebinds this judges who takes a cell, and a narrower answer there would hand a copy to members that share storage today.
            return followsRebinds ? TypeNameEmitter.IsHeldByReference(type) : TypeNameEmitter.IsReferenceKind(type);
        }

        private bool OnReceiver(InvocationExpression call)
        {
            if(call.Method is not { Modifiers.IsStatic: false } method)
            {
                return false;
            }

            return Operands.ReceiverOf(call) is { } receiver
                ? Through(receiver) && (StructReceivers.ByLocation(method) || AsyncReceiverStorage.Location(receiver) is not null)
                : parameter is null && call.Receiver is MethodReferenceExpression;
        }

        private Writes On(Expression? receiver)
        {
            return receiver is null or ThisExpression ? this : For(PurityJudge.DefinitionOf(receiver.Type) as StructType);
        }

        private Writes For(StructType? type)
        {
            return ReferenceEquals(type, conformer) ? this : new Writes(parameter, visited, type, followsRebinds);
        }

        private bool Calls(Method method)
        {
            var declaration = method.SourceDeclaration ?? method;
            if(Closing(declaration.DeclaringType) is { } closing)
            {
                declaration = ConformanceAnswers.Method(declaration, closing, [.. ConformanceAnalyzer.Fillers(conformer!)],
                    mappings: null, AsyncPromotion.Interner, conformer)?.Member ?? declaration;
            }

            if(declaration.DeclaringBlock is not null)
            {
                return StructReceivers.ByLocation(declaration);
            }

            return AsyncReceiverSignatures.MayAliasReceiver(declaration) || (!declaration.Modifiers.IsReadonly && declaration.DeclaringType is not StructType { IsReadonly: true }
                && (declaration.Body is null || new Writes(null, visited, conformer ?? declaration.DeclaringType as StructType, followsRebinds).In(declaration.Body)));
        }

        private TypeSubstitution? Closing(MemberType? owner)
        {
            return conformer is not null && owner is AbstractType
                ? ConformanceAnalyzer.Reached(AbsorbedAbstracts.WithWithheld(conformer), AsyncPromotion.Interner, conformer)
                    .FirstOrDefault(entry => ReferenceEquals(entry.Abstract, owner)).Substitution
                : null;
        }

        private Property? Answer(Property? property)
        {
            return property is not null && Closing(property.DeclaringType) is { } closing && AsyncPromotion.Interner is { } interner
                ? ConformanceAnswers.Property(property, closing, [.. ConformanceAnalyzer.Fillers(conformer!)], mappings: null, interner)?.Member ?? property
                : property;
        }

        private Indexer? Answer(Indexer? indexer)
        {
            return indexer is not null && Closing(indexer.DeclaringType) is { } closing && AsyncPromotion.Interner is { } interner
                ? ConformanceAnswers.Indexer(indexer, closing, [.. ConformanceAnalyzer.Fillers(conformer!)], interner) ?? indexer
                : indexer;
        }

        private bool Reads(Property? property)
        {
            return Accessor(Answer(property)?.Getter);
        }

        private bool Reads(IndexExpression index)
        {
            return Accessor(Answer(index.Indexer)?.Getter) || Reads(index.FromEnd?.Count) || Slice(index.Slice);
        }

        private bool Sets(Property? property)
        {
            var setter = Answer(property)?.Setter;
            return setter?.IsAuto == true || Accessor(setter);
        }

        private bool Sets(Indexer indexer)
        {
            return Accessor(Answer(indexer)?.Setter);
        }

        private bool Accessor(PropertyAccessor? part)
        {
            return (part?.Body ?? (object?)part?.ExpressionBody) is { } root && new Writes(null, visited, conformer, followsRebinds).In(root);
        }

        private bool Slice(CountedSlice? slice)
        {
            return slice is not null && (Accessor(Answer(slice.Count)?.Getter) || Accessor(Answer(slice.Indexer)?.Getter) || (slice.Method is { } method && Calls(method)));
        }

        private bool PatternReads(Pattern pattern)
        {
            return pattern switch
            {
                PropertyPattern property => property.Subpatterns.Any(part => (part.Member is PropertyResult found && Reads(found.Property))
                    || (part.Member is FieldResult && !IsReference(part.MemberType) && For(PurityJudge.DefinitionOf(part.MemberType) as StructType).PatternReads(part.Pattern))),
                ListPattern list => Accessor(Answer(list.Count)?.Getter) || Accessor(Answer(list.Indexer)?.Getter) || Slice(list.Slice),
                _ => BodyWalker.ChildrenOf(pattern).OfType<Pattern>().Any(PatternReads),
            };
        }

        private bool Stores(Expression target)
        {
            return target switch
            {
                PropertyReferenceExpression { Property: var property } when !property.Modifiers.IsRef =>
                    parameter is null && !property.Modifiers.IsStatic && Sets(property),
                MemberAccessExpression { Member: PropertyResult { Property: var property }, Receiver: var receiver } when !property.Modifiers.IsRef =>
                    Through(receiver) && On(receiver).Sets(property),
                IndexExpression { Indexer: { } indexer, Receiver: var receiver } when !indexer.Modifiers.IsRef =>
                    Through(receiver) && On(receiver).Sets(indexer),
                _ => Location(target),
            };
        }

        private bool Passes(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Method? callee)
        {
            for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
            {
                var formal = parameters[i];
                if(!formal.Modifier.IsReadonly && LendingConvention.PassesLocation(formal) && Location(arguments[i]))
                {
                    var declaration = callee?.SourceDeclaration ?? callee;
                    if(declaration?.Body is null || new Writes(declaration.ParametersList[i], visited, null, followsRebinds).In(declaration.Body))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    private sealed class Rebinding(HashSet<RefRebindStatement> reaching) : IFlowLattice<ImmutableHashSet<LocalVariable>>
    {
        public ImmutableHashSet<LocalVariable> Join(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
        {
            return left.Union(right);
        }

        public bool Same(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
        {
            return left.SetEquals(right);
        }

        public ImmutableHashSet<LocalVariable> Transfer(ImmutableHashSet<LocalVariable> state, FlowStep step)
        {
            return step switch
            {
                { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement { Local: { } local } rebind } => reaching.Contains(rebind) ? state.Add(local) : state.Remove(local),
                { Kind: FlowStepKind.Declare, Variable: { } declared } => state.Remove(declared),
                _ => state,
            };
        }
    }
}