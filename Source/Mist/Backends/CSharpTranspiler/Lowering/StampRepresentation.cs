using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which stampable type parameters C# cannot bound by <c>unmanaged</c>. A struct with no Mist storage is stampable
/// whatever its parameters are, yet one that keeps a construction factory, a default witness or a closing witness
/// keeps it in a hidden field, so C# calls it managed. A parameter some closing fills with such a struct, or with a type
/// mentioning a parameter so filled, is bounded by <c>struct</c> instead, and its storage starts from the default
/// that carries the hidden fields, registered (<see cref="StorageStamping"/>) or, where only the writer can name the
/// closing, in the parameter's witness. A parameter whose every use is a plain bit pattern
/// keeps <c>unmanaged</c>, and so does one that leads to a <c>stackalloc</c>, to a CLR parameter declared
/// <c>unmanaged</c>, or to a closing whose products no finite list names, coming from a pack or from a closing that
/// nests itself.
/// </summary>
internal sealed class StampRepresentation : IDisposable
{
    [ThreadStatic]
    private static StampRepresentation? current;

    private readonly HashSet<TypeParameter> managed;

    private readonly bool holdsWitnesses;

    private StampRepresentation(HashSet<TypeParameter> managed, bool holdsWitnesses)
    {
        this.managed = managed;
        this.holdsWitnesses = holdsWitnesses;
    }

    public static bool AnyManaged => current?.managed.Count > 0;

    public static IDisposable Enter(ProgramModelClass model)
    {
        var roots = EmittedSources.Bodies(model).Select(root => root.Root).ToList();
        var allocated = roots.SelectMany(BodyWalker.DescendantsAndSelf).OfType<StackallocExpression>().Select(allocation => allocation.ElementType);
        var closings = SlotSensitivity.Closings(model, roots).ToList();
        var managed = Decide(closings, SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0), allocated);
        SpikeReport.Count("StampRepresentation", managed.Count);
        return Enter(managed, managed.Any(ClosingWitnesses.IsWitnessed) || closings.SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments))
            .Any(fill => managed.Contains(fill.First) && KeepsWitness(fill.Second)));
    }

    public static IDisposable Enter(IEnumerable<TypeParameter> parameters, bool holdsWitnesses = false)
    {
        current = new StampRepresentation(new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance), holdsWitnesses);
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static bool IsManaged(TypeParameter parameter)
    {
        return current?.managed.Contains(TypeParameterReach.Written(parameter)) == true;
    }

    public static HashSet<TypeParameter> Decide(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IEnumerable<IMistType> stackAllocated)
    {
        var every = closings.SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments)).ToList();
        var fills = every.Where(fill => Represented(fill.First)).ToList();
        var seeds = fills.Where(fill => KeepsHidden(fill.Second)).Select(fill => fill.First).ToList();

        if(seeds.Count == 0)
        {
            return new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        }

        var linked = answers.SelectMany(answer => answer.Slot.TypeParametersList.Zip(answer.Answer.TypeParametersList))
            .Where(link => Represented(link.First) || Represented(link.Second)).ToList();
        var flows = fills.SelectMany(fill => TypeParameterReach.Collect(fill.Second).Where(Represented).Select(source => (Source: source, Target: fill.First)))
            .Concat(linked.Select(link => (Source: link.First, Target: link.Second)))
            .Concat(linked.Select(link => (Source: link.Second, Target: link.First)))
            .ToList();
        var untraced = Untraced(every, fills.Where(fill => KeepsHidden(fill.Second)).ToList());
        var bound = Closure(
            fills.Where(fill => KeepsHidden(fill.Second) && TypeParameterReach.Collect(fill.Second).Any(untraced.Contains))
                .Select(fill => fill.First)
                .Concat(untraced.Where(Represented))
                .Concat(stackAllocated.SelectMany(TypeParameterReach.Collect))
                .Concat(fills.Select(fill => fill.First).Concat(linked.SelectMany(link => new[] { link.First, link.Second })).Where(Fixed)),
            flows.Select(flow => (flow.Target, flow.Source)).ToList());

        return Closure(seeds.Where(seed => !bound.Contains(seed)), flows);
    }

    private static HashSet<TypeParameter> Untraced(
        IReadOnlyList<(TypeParameter Target, IMistType Argument)> fills, IReadOnlyList<(TypeParameter Target, IMistType Argument)> factored)
    {
        var flows = fills.SelectMany(fill => TypeParameterReach.Collect(fill.Argument).Select(source => (Source: source, fill.Target))).ToList();
        var read = factored.SelectMany(fill => TypeParameterReach.Collect(fill.Argument).Append(fill.Target));
        var reaching = Closure(read, flows.Select(flow => (flow.Target, flow.Source)).ToList());
        var growing = fills.Where(fill => reaching.Contains(fill.Target) && BodyEmitter.Unaliased(fill.Argument) is not TypeParameter
            && TypeParameterReach.Collect(fill.Argument).Any(Closure([fill.Target], flows).Contains));

        return Closure(reaching.Where(parameter => parameter.IsPack).Concat(growing.Select(fill => fill.Target)), flows);
    }

    /// <summary>
    /// Whether storage of the type starts from a default that carries its hidden fields. One that keeps a witness is
    /// asked only where a parameter admits such a struct, since C# refuses every other program that stores one.
    /// </summary>
    public static bool Supplies(IMistType type)
    {
        return current?.holdsWitnesses == true ? KeepsHidden(type) : KeepsFactory(type);
    }

    public static bool SuppliesWitnessed(IMistType type)
    {
        return current?.holdsWitnesses == true && KeepsHidden(type);
    }

    private static bool KeepsHidden(IMistType type)
    {
        return Holds(type, held => ConstructorWitnesses.RequiredBy(held).Count > 0) || KeepsWitness(type);
    }

    public static bool KeepsFactory(IMistType type)
    {
        return Holds(type, held => ConstructorWitnesses.RequiredBy(held).Count > 0) && !KeepsWitness(type);
    }

    private static bool KeepsWitness(IMistType type)
    {
        return Holds(type, held => Defaultability.DeclarationOf(held) is StructType declaration
            && (DefaultWitnesses.Stored(declaration).Count > 0 || ClosingWitnesses.Stored(declaration).Count > 0
                || ConstructorWitnesses.Stored(declaration).Any(factory => ClosingWitnesses.IsFactored(factory.Parameter))));
    }

    internal static bool Holds(IMistType type, Func<IMistType, bool> keeps, bool inherited = false)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<IMistType>([type]);

        while(pending.TryPop(out var next))
        {
            var held = BodyEmitter.Unaliased(TypeNameEmitter.Closed(next));
            var layout = ValueStorage.Describe(held);

            if(!IsStructValue(held) || !seen.Add(TypeNameEmitter.Emit(held)))
            {
                continue;
            }

            if(held is not ITupleType && keeps(held))
            {
                return true;
            }

            foreach(var field in layout.Fields)
            {
                pending.Push(field.Type);
            }

            if(inherited && layout.BaseType is { } baseType)
            {
                pending.Push(baseType);
            }
        }

        return false;
    }

    internal static bool IsStructValue(IMistType type)
    {
        return type is ITupleType or StructType { IsSupplied: false } or ConstructedType { Definition: StructType { IsSupplied: false } };
    }

    internal static bool Represented(TypeParameter parameter)
    {
        return parameter.ClrDeclaresUnmanaged
            || parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable);
    }

    internal static bool Fixed(TypeParameter parameter)
    {
        return parameter.ClrDeclaresUnmanaged || parameter.IsPack
            || parameter.DeclaringMethod is { SlotKind: not NativeSlotKind.None };
    }

    private static HashSet<TypeParameter> Closure(
        IEnumerable<TypeParameter> seeds, IReadOnlyList<(TypeParameter Source, TypeParameter Target)> flows)
    {
        var reached = new HashSet<TypeParameter>(seeds, ReferenceEqualityComparer.Instance);
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (source, target) in flows)
            {
                changed |= reached.Contains(source) && reached.Add(target);
            }
        }

        return reached;
    }
}