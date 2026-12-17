using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis;

internal static partial class CloneDispatch
{
    private sealed class CallableBindings(IEnumerable<MemberClosing> closings, ILookup<SyntaxNode, ClosingSite> abstractTargets)
    {
        private readonly ILookup<(object Target, SyntaxNode Node), MemberClosing> recorded =
            closings.ToLookup(closing => ((object)closing.Target, closing.Node));
        private readonly TypeInterner interner = new();
        private readonly Dictionary<object, List<TypeSubstitution>> known = new(ReferenceEqualityComparer.Instance);

        public IEnumerable<FunctionValueUses.Target> Targets(Expression site, Method method, TypeSubstitution environment)
        {
            method = method.SourceDeclaration ?? method;
            var bindings = recorded[(method.Scope!, site.Node)].Select(use => use.Substitution).DefaultIfEmpty(TypeSubstitution.Empty);
            if(QualifiedAnswers.SlotOwner(method) is null)
            {
                foreach(var binding in bindings)
                {
                    yield return Target(method, Close(binding, environment), abstractDispatch: false);
                }

                yield break;
            }

            foreach(var candidate in abstractTargets[site.Node])
            {
                if(candidate is not { Dispatch: { } dispatch, Method: { } implementation }
                    || !ReferenceEquals(dispatch.Call.Slot, method)
                    || !MayReceive(environment.Apply(dispatch.Call.Receiver, interner), dispatch))
                {
                    continue;
                }

                foreach(var binding in bindings)
                {
                    var arguments = method.TypeParametersList.Select(parameter => binding.Apply(parameter, interner)).ToArray();
                    var substitution = candidate.Substitution.Extend(TypeSubstitution.ForParameters(implementation.TypeParametersList, arguments));
                    yield return Target(implementation, Close(substitution, environment), abstractDispatch: true);
                }
            }
        }

        public IEnumerable<object> Callees(Expression site)
        {
            var method = site switch
            {
                InvocationExpression call => call.Method,
                FunctionReferenceExpression group => group.Method,
                _ => null,
            };
            if((method?.SourceDeclaration ?? method) is { Body: { } body } declaration && FunctionValueUses.FollowCallers(declaration))
            {
                yield return body;
            }

            foreach(var target in abstractTargets[site.Node])
            {
                if(target.Method is { Body: { } implementation })
                {
                    yield return implementation;
                }
            }

            foreach(var getter in Getters(site, TypeSubstitution.Empty))
            {
                yield return getter.Root;
            }
        }

        public IEnumerable<FunctionValueUses.GetterTarget> Getters(Expression site, TypeSubstitution environment)
        {
            if(CallableGetter.Of(site) is not { } accessor)
            {
                yield break;
            }

            if(accessor.Fixed && CallableGetter.RootOf(accessor.Getter) is { } root)
            {
                var bindings = recorded[(accessor.Scope, site.Node)].Select(use => use.Substitution).DefaultIfEmpty(TypeSubstitution.Empty);
                foreach(var binding in bindings)
                {
                    yield return new FunctionValueUses.GetterTarget(root, Canonical(root, Close(binding, environment)), accessor.Member as Indexer);
                }
            }

            foreach(var candidate in abstractTargets[site.Node])
            {
                if(candidate is { Dispatch: { } dispatch, Target: PropertyAccessor getter }
                    && ReferenceEquals(dispatch.Call.Slot, accessor.Member)
                    && MayReceive(environment.Apply(dispatch.Call.Receiver, interner), dispatch)
                    && CallableGetter.RootOf(getter) is { } body)
                {
                    yield return new FunctionValueUses.GetterTarget(body, Canonical(body, Close(candidate.Substitution, environment)), candidate.Indexer);
                }
            }
        }

        private FunctionValueUses.Target Target(Method method, TypeSubstitution closing, bool abstractDispatch)
        {
            return new FunctionValueUses.Target(method, Canonical(method, closing), abstractDispatch);
        }

        private TypeSubstitution Canonical(object target, TypeSubstitution closing)
        {
            if(closing.Bindings.Count == 0)
            {
                return TypeSubstitution.Empty;
            }

            if(!known.TryGetValue(target, out var entries))
            {
                known.Add(target, entries = []);
            }

            var canonical = entries.Find(other => Same(other, closing));
            if(canonical is null)
            {
                canonical = closing;
                entries.Add(canonical);
            }

            return canonical;
        }

        public TypeSubstitution Close(TypeSubstitution binding, TypeSubstitution environment)
        {
            var closing = binding.CloseArguments(environment, interner);
            if(ReferenceEquals(closing, binding))
            {
                return closing;
            }

            foreach(var (parameter, argument) in closing.Bindings)
            {
                var budget = 128;
                if(ExceedsBudget(argument, depth: 12, ref budget))
                {
                    closing = closing.With(parameter, UnknownType.Instance);
                }
            }

            return closing;
        }

        private static bool ExceedsBudget(IMistType type, int depth, ref int budget)
        {
            // A recursive call can expand the constructed arguments on every pass.
            if(--budget < 0 || depth == 0)
            {
                return true;
            }

            if(type is ConstructedType { Enclosing: { } enclosing } && ExceedsBudget(enclosing, depth - 1, ref budget))
            {
                return true;
            }

            var parts = type switch
            {
                AssociatedType associated => [associated.Closing, .. associated.Arguments],
                AnonymousType anonymous => anonymous.Fields.Select(field => field.Type),
                LiftedType { Value: TypePackValue pack } => pack.Elements,
                SpreadType spread => [spread.Operand],
                _ => Declarations.Parts(type),
            };
            foreach(var part in parts)
            {
                if(ExceedsBudget(part, depth - 1, ref budget))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Same(TypeSubstitution left, TypeSubstitution right)
        {
            return left.Bindings.Count == right.Bindings.Count && left.Bindings.All(pair =>
                right.Bindings.TryGetValue(pair.Key, out var value) && ContextKeys.Same(pair.Value, value));
        }
    }
}