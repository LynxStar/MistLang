using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The widths each variadic family is actually used at, which is what a C# emission has to be
/// specialized to: the language has no pack, so one declaration becomes one type per combination of
/// widths its packs were bound to.
/// <para>
/// PER WIDTH AND NOT PER CONSTRUCTION. Two constructions of a family at the same widths want the
/// same C# declaration -- a generic of that many parameters -- and differ only in what they pass it.
/// Specializing per construction would emit a type per distinct argument list and lose genericity
/// that C# is perfectly able to express.
/// </para>
/// </summary>
internal static class MonomorphSet
{
    public static Monomorph? TypeSpecialization(MemberType type, IReadOnlyList<int> widths)
    {
        return Monomorph.For(type.TypeParametersList, widths, ContainedParameters(type).Concat(EnclosingParameters(type.DeclaringType)));
    }

    private static IEnumerable<TypeParameter> ContainedParameters(MistType type)
    {
        if(type is IHasTypeParameters generic)
        {
            foreach(var parameter in generic.TypeParametersList)
            {
                yield return parameter;
            }
        }

        if(type is MemberType member)
        {
            foreach(var method in member.EnumerateDelegates())
            {
                foreach(var parameter in method.TypeParametersList)
                {
                    yield return parameter;
                }
            }
        }

        foreach(var nested in type.NestedTypes)
        {
            foreach(var parameter in ContainedParameters(nested))
            {
                yield return parameter;
            }
        }
    }

    /// <summary>
    /// SUFFIXED TO KEEP IT OFF AN ORDINARY GENERIC'S NAME, not to tell the specializations apart --
    /// C# overloads generic types on arity, so those are already distinct. Mist names a family by its
    /// SLOT count, so a one-pack <c>Box</c> and a two-parameter <c>Box</c> may both be declared, and
    /// the first specialized to width two would otherwise take exactly the C# name of the second. A
    /// bracketed pack argument reaches the variadic one even where the exact-arity one exists.
    /// </summary>
    public static string SpecializedName(string declaredName, IReadOnlyList<int> widths)
    {
        var name = MistType.StripArity(declaredName);
        return DistinctNames.Of($"{name}_{string.Join("_", widths)}", $"{name}[{string.Join(",", widths)}]");
    }

    /// <summary>
    /// A method never called is never specialized, which is correct: nothing names it.
    /// </summary>
    public static IEnumerable<Monomorph> MethodSpecializations(Method method, VariadicUseRegistry uses, MemberType? writer = null)
    {
        foreach(var widths in uses.WidthsOf(method))
        {
            if(Monomorph.For(method.TypeParametersList, widths, EnclosingParameters(method).Concat(EnclosingParameters(writer))) is { } monomorph)
            {
                yield return monomorph;
            }
        }
    }

    private static IEnumerable<TypeParameter> EnclosingParameters(Method method)
    {
        if(method.DeclaringBlock is { } block)
        {
            foreach(var parameter in block.TypeParametersList)
            {
                yield return parameter;
            }
        }

        foreach(var parameter in EnclosingParameters(method.DeclaringType))
        {
            yield return parameter;
        }
    }

    private static IEnumerable<TypeParameter> EnclosingParameters(MistType? type)
    {
        for(; type is not null; type = type.DeclaringType)
        {
            if(type is IHasTypeParameters generic)
            {
                foreach(var parameter in generic.TypeParametersList)
                {
                    yield return parameter;
                }
            }
        }
    }

    /// <summary>
    /// The types are ordered so emission is deterministic.
    /// </summary>
    public static (IReadOnlyList<(MistType Definition, IReadOnlyList<int> Widths)> Types,
        VariadicUseRegistry Methods, SpecializationUse? Growth) Discover(ProgramModelClass model)
    {
        var discovered = Discover(model, defaulted: true);
        return discovered.Growth is null ? discovered : Discover(model, defaulted: false);
    }

    private static (IReadOnlyList<(MistType Definition, IReadOnlyList<int> Widths)> Types,
        VariadicUseRegistry Methods, SpecializationUse? Growth) Discover(ProgramModelClass model, bool defaulted)
    {
        var found = new SortedSet<(string Name, string Widths)>();
        var definitions = new Dictionary<string, MistType>(StringComparer.Ordinal);
        var entries = new Dictionary<(string, string), IReadOnlyList<int>>();
        var methods = new VariadicUseRegistry();
        var pending = new Queue<Monomorph>();
        var growth = new PackWidthGrowth();
        var answers = new Lazy<ILookup<Method, Method>>(() => PackSlotAnswers.Of(model));

        void enqueue(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<int> widths)
        {
            if(Monomorph.For(parameters, widths) is { } monomorph)
            {
                pending.Enqueue(monomorph);
            }
        }

        SpecializationUse? require(ConstructedType constructed, Monomorph? monomorph)
        {
            if(constructed.Definition is not MistType definition
                || definition is not IHasTypeParameters generic
                || Widths(generic.TypeParametersList, constructed.TypeArguments, monomorph) is not { } widths)
            {
                return null;
            }

            if(monomorph is not null && growth.Find(generic, constructed.TypeArguments, monomorph, widths) is { } growing)
            {
                return growing;
            }

            var key = (definition.FullyQualifiedName, string.Join("_", widths));

            if(found.Add(key))
            {
                definitions[definition.FullyQualifiedName] = definition;
                entries[key] = widths;
                enqueue(generic.TypeParametersList, widths);
            }

            return null;
        }

        // A call through an abstract runs the member that fills the slot, so that member is needed at the call's widths too.
        // Where that never ends, a slot with a default still compiles without it: the default answers the widths left out.
        SpecializationUse? record(Method method, IReadOnlyList<int> widths)
        {
            if(!methods.Record(method, widths))
            {
                return null;
            }

            enqueue(method.TypeParametersList, widths);

            if(method.DeclaringType is not AbstractType || (method.Body is not null && !defaulted))
            {
                return null;
            }

            foreach(var answer in answers.Value[method.SourceDeclaration ?? method])
            {
                if((growth.FindAnswering(method, answer, widths) ?? record(answer, widths)) is { } growing)
                {
                    return growing;
                }
            }

            return null;
        }

        var constructions = model.TypeInterner.ConstructedTypes.ToList();
        var calls = model.GenericCalls.All().ToList();

        foreach(var constructed in constructions)
        {
            _ = require(constructed, monomorph: null);
        }

        foreach(var (method, widths) in model.VariadicUses.All())
        {
            _ = record(method, widths);
        }

        // A SPECIALIZATION ASKS FOR MORE. `Outer<params TArgs> { Inner<TArgs...> nested; }` at width
        // two needs Inner at width two, and nothing constructs Inner directly -- the only
        // construction of it is symbolic and names no width until Outer's is fixed. A call forwarding
        // the pack asks the same of the method it calls. So the set is closed rather than collected:
        // each specialization is read against every construction and call that names its packs,
        // wherever in the declaration they were written, until nothing new appears.
        while(pending.Count > 0)
        {
            var monomorph = pending.Dequeue();

            foreach(var constructed in constructions)
            {
                if(require(constructed, monomorph) is { } growing)
                {
                    return ([], methods, growing);
                }
            }

            foreach(var (method, typeArguments) in calls)
            {
                if(Widths(method.TypeParametersList, typeArguments, monomorph) is not { } widths)
                {
                    continue;
                }

                if((growth.Find(method, typeArguments, monomorph, widths) ?? record(method, widths)) is { } growing)
                {
                    return ([], methods, growing);
                }
            }
        }

        return ([.. found.Select(entry => (definitions[entry.Name], entries[entry]))], methods, null);
    }

    /// <summary>
    /// How many types each of the definition's packs holds in this construction, or null when it
    /// has no pack or one the construction left open -- a construction inside the family's own
    /// declaration among them, which names no width and asks for no specialization unless the
    /// specialization in scope supplies one.
    /// </summary>
    private static IReadOnlyList<int>? Widths(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments, Monomorph? monomorph)
    {
        var widths = new List<int>();

        for(var i = 0; i < parameters.Count && i < arguments.Count; i++)
        {
            if(parameters[i].PackKind == TypePackKind.None)
            {
                continue;
            }

            if(arguments[i] is not LiftedType { Value: TypePackValue pack }
                || Width(pack, monomorph) is not { } width)
            {
                return null;
            }

            widths.Add(width);
        }

        return widths.Count == 0 ? null : widths;
    }

    private static int? Width(TypePackValue pack, Monomorph? monomorph)
    {
        var width = 0;

        foreach(var element in pack.Elements)
        {
            if(element is not SpreadType spread)
            {
                width++;
                continue;
            }

            if(monomorph is null || spread.Operand is not TypeParameter operand || !monomorph.Binds(operand))
            {
                return null;
            }

            width += monomorph.Expansion(operand).Count;
        }

        return width;
    }
}