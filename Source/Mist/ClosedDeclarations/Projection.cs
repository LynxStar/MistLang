using System.Reflection;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ClosedDeclarations;

internal sealed class Projection(Model model)
{
    private readonly NodeCopies nodes = new();
    private readonly Dictionary<IHasTypeParameters, List<Closing>> selected = [];
    private readonly Dictionary<IHasTypeParameters, Family> families = Families.Collect(model);
    private readonly Dictionary<object, List<object>> parents = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> replacements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Dictionary<FieldInfo, object>> edits = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Closing> receivers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, Method> targets = new(ReferenceEqualityComparer.Instance);

    public Model Build(SlotRefinements refinements)
    {
        var serial = 0;
        foreach(var family in families.Values.Where(family => family.Refusal is null))
        {
            var name = family.Definition is Method method ? method.Name : MistType.StripArity(((ConcreteType)family.Definition).Name);
            var group = new List<Closing>();
            try
            {
                foreach(var arguments in family.Closings)
                {
                    var copy = new Closing(nodes, family, arguments, $"{name}__closed{++serial}");
                    copy.Build();
                    group.Add(copy);
                }

                selected.Add(family.Definition, group);
            }
            catch(NotSupportedException refusal)
            {
                family.Refusal = refusal.Message;
            }
        }

        while(true)
        {
            var count = selected.Count;
            parents.Clear();
            edits.Clear();
            receivers.Clear();
            targets.Clear();
            foreach(var (_, unit) in SourceTypes.UnitsOf(model))
            {
                Scan(unit);
            }

            if(selected.Count == count)
            {
                break;
            }
        }

        Families.Report(families.Values);
        if(selected.Count == 0)
        {
            return model;
        }

        Reconnect();
        var result = ProjectModel();
        Survey.Record(result, selected.Values.SelectMany(group => group).Select(copy => Project(copy.Declaration)), refinements, nodes);
        return result;
    }

    private void Refuse(IHasTypeParameters family, string reason)
    {
        if(selected.Remove(family))
        {
            families[family].Refusal = reason;
        }
    }

    private Closing? Find(IHasTypeParameters family, IReadOnlyList<IMistType> arguments)
    {
        if(!selected.TryGetValue(family, out var copies))
        {
            return null;
        }

        var found = copies.Find(copy => Family.Same(copy.Arguments, arguments));
        if(found is null)
        {
            Refuse(family, "unmatched reference");
        }

        return found;
    }

    private void SelectReceiver(object node)
    {
        if(node is InvocationExpression { Method: { } method } invocation && Find(method, Families.Arguments(invocation.Receiver)) is { } called)
        {
            targets[invocation.Receiver] = (Method)called.Declaration;
            receivers[node] = called;
            receivers[invocation.Receiver] = called;
        }
        else if(node is FunctionReferenceExpression reference && Find(reference.Method, reference.TypeArguments) is { } function)
        {
            receivers[node] = function;
            targets[reference] = (Method)function.Declaration;
        }

        var holder = node switch
        {
            NewExpression allocation => allocation.Type,
            InvocationExpression { Receiver: MemberAccessExpression access } => access.Receiver.Type,
            MemberAccessExpression access => access.Receiver.Type,
            FunctionReferenceExpression functionValue => functionValue.Receiver?.Type,
            _ => null,
        };
        if(holder is ConstructedType { Definition: ConcreteType owner } type && Find(owner, type.TypeArguments) is { } copy)
        {
            receivers[node] = copy;
            if(node is MemberAccessExpression { Member: { } member })
            {
                receivers[member] = copy;
            }

            if(node is NewExpression creation)
            {
                foreach(var assignment in creation.Initializer)
                {
                    if(assignment.Member is { } initialized)
                    {
                        receivers[initialized] = copy;
                    }
                }
            }
        }
    }

    private object Redirect(object parent, object child)
    {
        if(child is ConstructedType { Definition: ConcreteType type } use && selected.ContainsKey(type))
        {
            if(parent is IMistType and not DeclaredType)
            {
                Refuse(type, "nested type use");
                return child;
            }

            return Find(type, use.TypeArguments)?.Declaration ?? child;
        }

        var definition = child switch
        {
            Method method when selected.ContainsKey(method) => (IHasTypeParameters)method,
            Method method => method.DeclaringType,
            Property property => property.DeclaringType,
            Field field => field.DeclaringType,
            ConcreteType concrete => concrete,
            _ => null,
        };
        if(definition is null || !selected.TryGetValue(definition, out var group))
        {
            return child;
        }

        if(receivers.TryGetValue(parent, out var copy) && group.Contains(copy) && copy.TryMember(child, out var replacement))
        {
            return replacement;
        }

        Refuse(definition, $"unresolved receiver in {parent.GetType().Name}");
        return child;
    }

    private object Expand(object parent, object value)
    {
        if(parent is CompilationUnit && value is List<DeclaredType> types && types.Any(type => type is ConcreteType concrete && selected.ContainsKey(concrete)))
        {
            return types.SelectMany(type => type is ConcreteType concrete && selected.TryGetValue(concrete, out var copies)
                ? copies.Select(copy => (DeclaredType)copy.Declaration) : [type]).ToList();
        }

        if(parent is MemberType && value is List<Method> methods && methods.Exists(selected.ContainsKey))
        {
            return methods.SelectMany(method => selected.TryGetValue(method, out var copies)
                ? copies.Select(copy => (Method)copy.Declaration) : [method]).ToList();
        }

        return value;
    }

    private void Scan(object node)
    {
        if(!parents.TryAdd(node, []))
        {
            return;
        }

        if(node is DeclaredType { Assembly.HasMistSource: false } or Method { DeclaringType.Assembly.HasMistSource: false }
            or Property { DeclaringType.Assembly.HasMistSource: false } or Field { DeclaringType.Assembly.HasMistSource: false })
        {
            return;
        }

        SelectReceiver(node);
        foreach(var field in nodes.Fields(node))
        {
            if(field.GetValue(node) is not { } original)
            {
                continue;
            }

            if(node is Expression callee && targets.TryGetValue(callee, out var target))
            {
                if(field.Name == "<TypeArguments>k__BackingField")
                {
                    Edit(node, field, Array.Empty<IMistType>());
                    continue;
                }

                if(field.Name == "<Type>k__BackingField" && callee is not FunctionReferenceExpression)
                {
                    Edit(node, field, target.ReturnType);
                    continue;
                }
            }

            var value = Expand(node, original);
            var updated = NodeCopies.Map(value, child =>
            {
                if(!NodeCopies.IsNode(child))
                {
                    return child;
                }

                var target = Redirect(node, child);
                Scan(target);
                parents[target].Add(node);
                return target;
            });
            if(!ReferenceEquals(updated, original))
            {
                Edit(node, field, updated);
            }
        }
    }

    private void Edit(object source, FieldInfo field, object value)
    {
        if(!edits.TryGetValue(source, out var changes))
        {
            edits.Add(source, changes = []);
        }

        changes[field] = value;
    }

    private object Project(object value)
    {
        return replacements.GetValueOrDefault(value, value);
    }

    private void Reconnect()
    {
        var pending = new Queue<object>(edits.Keys);
        while(pending.TryDequeue(out var source))
        {
            if(replacements.ContainsKey(source))
            {
                continue;
            }

            replacements[source] = NodeCopies.Copy(source);
            foreach(var parent in parents[source])
            {
                pending.Enqueue(parent);
            }
        }

        foreach(var (source, copy) in replacements)
        {
            foreach(var field in nodes.Fields(source))
            {
                if((edits.GetValueOrDefault(source)?.GetValueOrDefault(field) ?? field.GetValue(source)) is { } value)
                {
                    field.SetValue(copy, NodeCopies.Map(value, Project));
                }
            }

            if(source is MemberAccessExpression access && targets.TryGetValue(access, out var target))
            {
                nodes.Set(copy, "MemberName", target.Name);
            }
        }
    }

    private Model ProjectModel()
    {
        var result = (Model)NodeCopies.Copy(model);
        var assemblies = new List<MistAssembly>();
        foreach(var assembly in model.Assemblies)
        {
            if(assembly.CompilationUnits.Any(replacements.ContainsKey))
            {
                var next = (MistAssembly)NodeCopies.Copy(assembly);
                nodes.Set(next, "CompilationUnits", NodeCopies.Map(assembly.CompilationUnits, Project));
                nodes.Set(next, "EntryPoints", NodeCopies.Map(assembly.EntryPoints, Project));
                assemblies.Add(next);
                if(assembly == model.SelfAssembly)
                {
                    nodes.Set(result, "SelfAssembly", next);
                }
            }
            else
            {
                assemblies.Add(assembly);
            }
        }

        nodes.Set(result, "assemblies", assemblies);
        var types = new Dictionary<string, IMistType>();
        foreach(var (key, type) in model.TypesByFQN)
        {
            if(type is ConcreteType owner && selected.TryGetValue(owner, out var copies))
            {
                foreach(var copy in copies)
                {
                    var closed = (ConcreteType)Project(copy.Declaration);
                    types.Add(closed.FullyQualifiedName, closed);
                }
            }
            else
            {
                types.Add(key, (IMistType)Project(type));
            }
        }

        nodes.Set(result, "typesByFQN", types);
        var calls = new GenericCallRegistry();
        foreach(var (method, arguments) in model.GenericCalls.All())
        {
            if(!selected.ContainsKey(method))
            {
                calls.Record((Method)Project(method), arguments);
            }
        }

        foreach(var method in model.GenericCalls.OfBlocks())
        {
            calls.Record((Method)Project(method), []);
        }

        foreach(var read in model.GenericCalls.Reads())
        {
            calls.Record((ExtensionPropertyAccessExpression)Project(read));
        }

        nodes.Set(result, "GenericCalls", calls);
        var interner = (TypeInterner)NodeCopies.Copy(model.TypeInterner);
        var sequence = new InternedSequence<ConstructedType>();
        foreach(var type in model.TypeInterner.ConstructedTypes)
        {
            if(type.Definition is not ConcreteType concrete || !selected.ContainsKey(concrete))
            {
                sequence.Add(type);
            }
        }

        nodes.Set(interner, "constructedSequence", sequence);
        nodes.Set(result, "TypeInterner", interner);
        result.Clones = new CloneDerivation(SourceTypes.Of(result));
        return result;
    }
}