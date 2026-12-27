using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis;

internal static partial class CloneDispatch
{
    private sealed class StaticInitializationUses
    {
        private readonly HashSet<ClassType> precise = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<ClassType> entries = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, object> owners = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<SyntaxNode, object> syntaxOwners = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Scope, Method> helpers = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, HashSet<Method>> callees = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<Method> methodValues = new(ReferenceEqualityComparer.Instance);

        public void Register(SourceRoot body, ConcreteType? initializer)
        {
            if(initializer is ClassType type && new TypeInitializer(type).IsPrecise)
            {
                _ = precise.Add(type);
                owners[body.Root] = type;
                if(body.Assembly.IsLibrary)
                {
                    _ = entries.Add(type);
                }
            }
            else if(body.Member is Method { Scope: { } scope, IsTopLevelProgram: false, ImplementedClosing: null } helper
                && helper.Modifiers.IsStatic && !body.Assembly.EntryPoints.Contains(helper) && FunctionValueUses.KnownCallers(body, helper))
            {
                helpers[scope] = helper;
                owners[body.Root] = helper;
            }

            if(body.Member is Method { DeclaringType: ClassType entryType } method && body.Assembly.EntryPoints.Contains(method))
            {
                _ = entries.Add(entryType);
            }
        }

        public void Record(object node, SourceRoot body)
        {
            if(node is FunctionReferenceExpression group)
            {
                _ = methodValues.Add(group.Method.SourceDeclaration ?? group.Method);
            }

            if(!owners.TryGetValue(body.Root, out var owner))
            {
                return;
            }

            owners[node] = owner;
            if(SyntaxOf(node) is { } syntax)
            {
                syntaxOwners[syntax] = owner;
            }

            if(Callee(node) is { } method)
            {
                if(!callees.TryGetValue(owner, out var targets))
                {
                    callees.Add(owner, targets = new HashSet<Method>(ReferenceEqualityComparer.Instance));
                }

                _ = targets.Add(method);
            }
        }

        private static Method? Callee(object node)
        {
            var method = node switch
            {
                InvocationExpression call => call.Method,
                FunctionReferenceExpression group => group.Method,
                _ => null,
            };
            return method?.SourceDeclaration ?? method;
        }

        public HashSet<object> Dormant()
        {
            var dormant = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var pending = new Queue<object>(precise.Except(entries));
            foreach(var method in helpers.Values)
            {
                if(methodValues.Contains(method) || (method.DeclaringType is ClassType type && precise.Contains(type)))
                {
                    pending.Enqueue(method);
                }
            }

            while(pending.TryDequeue(out var owner))
            {
                if(!dormant.Add(owner) || !callees.TryGetValue(owner, out var calls))
                {
                    continue;
                }

                foreach(var method in calls)
                {
                    if(method.Scope is { } scope && helpers.TryGetValue(scope, out var helper))
                    {
                        pending.Enqueue(helper);
                    }
                }
            }

            return dormant;
        }

        public bool Activate(List<(object Node, Scope? Scope)> nodes, HashSet<object> dormant)
        {
            if(dormant.Count == 0)
            {
                return false;
            }

            var count = dormant.Count;
            foreach(var (node, scope) in nodes)
            {
                if(Callee(node) is { } method)
                {
                    _ = dormant.Remove(method);
                }

                foreach(var target in Triggered(node, scope))
                {
                    _ = dormant.Remove(target);
                }
            }

            return count != dormant.Count;
        }

        public bool Active(object node, HashSet<object> dormant)
        {
            return dormant.Count == 0 || !owners.TryGetValue(node, out var owner) || !dormant.Contains(owner);
        }

        public bool Active(MemberClosing closing, HashSet<object> dormant)
        {
            if(dormant.Count == 0)
            {
                return true;
            }

            for(var current = closing.Node; current is not null; current = current.Parent)
            {
                if(syntaxOwners.TryGetValue(current, out var owner))
                {
                    return !dormant.Contains(owner);
                }
            }

            return DeclarationScope(closing.BoundIn) switch
            {
                InitializerScope { Parent: TypeScope { Type: ClassType type } } => !dormant.Contains(type),
                { } scope when helpers.TryGetValue(scope, out var method) => !dormant.Contains(method),
                _ => true,
            };
        }

        private IEnumerable<object> Triggered(object node, Scope? scope)
        {
            foreach(var trigger in TypeInitializer.TriggeredBy(node))
            {
                if(trigger.Member is { } member && helpers.TryGetValue(member, out var helper))
                {
                    yield return helper;
                }

                if(Initializes(trigger, scope) is ClassType type && precise.Contains(type))
                {
                    yield return type;
                }
            }

            if(node is FunctionReferenceExpression group
                && TypeInitializer.StaticCall(group.Method, group.Receiver) is { } callable
                && Initializes(callable, scope) is ClassType groupType && precise.Contains(groupType))
            {
                yield return groupType;
            }

            if(node is NewExpression allocation && ValueType(allocation.Type) is TypeParameter parameter)
            {
                foreach(var type in precise.Where(type => Compatible(parameter, type)))
                {
                    yield return type;
                }
            }
        }
    }

    private static Dictionary<object, InitializerScope> StaticStorageScopes(IEnumerable<ConcreteType> types,
        HashSet<PropertyAccessor> backingAccessors)
    {
        var scopes = new Dictionary<object, InitializerScope>(ReferenceEqualityComparer.Instance);
        foreach(var type in types)
        {
            foreach(var field in type.FieldsList)
            {
                if(field is { Modifiers.IsStatic: true, Scope: { } scope })
                {
                    scopes[scope] = type.StaticInitializers;
                }
            }

            foreach(var property in type.PropertiesList)
            {
                if(property is { Modifiers.IsStatic: true, HasBackingStorage: true, Scope: { } scope })
                {
                    scopes[scope] = type.StaticInitializers;
                    foreach(var accessor in new[] { property.Getter, property.Setter })
                    {
                        if(accessor is not null && (accessor.IsAuto || backingAccessors.Contains(accessor)))
                        {
                            scopes[accessor] = type.StaticInitializers;
                        }
                    }
                }
            }
        }

        return scopes;
    }

}