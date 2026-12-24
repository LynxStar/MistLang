using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a construction of a variadic family is written in C#: the specialization for its widths,
/// with each pack's elements standing where the pack did.
/// </summary>
internal static class MonomorphReference
{
    private static bool Expand(TypePackValue pack, out List<IMistType> elements)
    {
        elements = [];

        foreach(var element in pack.Elements)
        {
            if(element is not SpreadType spread)
            {
                elements.Add(element);
                continue;
            }

            if(Monomorph.InScope() is not { } monomorph
                || spread.Operand is not TypeParameter operand
                || !monomorph.Binds(operand))
            {
                return false;
            }

            elements.AddRange(monomorph.Expansion(operand));
        }

        return true;
    }

    /// <summary>
    /// The types a pack holds where it is being emitted, read off whatever closed it there: the
    /// specialization in scope for a pack that is still its own parameter, or the elements a base list
    /// wrote for it, which is all a member restated into a conformer has. Null while it is open.
    /// </summary>
    public static IReadOnlyList<IMistType>? Elements(IMistType pack)
    {
        return pack switch
        {
            TypeParameter open when Monomorph.InScope() is { } monomorph && monomorph.Binds(open) => monomorph.Expansion(open),
            LiftedType { Value: TypePackValue closed } when Expand(closed, out var elements) => elements,
            _ => null,
        };
    }

    /// <summary>
    /// What each pack of a declaration became where a body names that declaration bare, as it names a type nested in it.
    /// </summary>
    public static Dictionary<TypeParameter, IReadOnlyList<TypeParameter>> Expansions(IReadOnlyList<TypeParameter> parameters)
    {
        return Monomorph.InScope() is { } monomorph
            ? Monomorph.PacksIn(parameters).Where(monomorph.Binds).ToDictionary(pack => pack, monomorph.Expansion)
            : [];
    }

    public static int? Width(IMistType pack)
    {
        return Elements(pack)?.Count;
    }

    /// <summary>
    /// The widths a call bound a method's packs to, or null when the callee has no pack or one is
    /// still symbolic -- a call made from inside another variadic declaration, outside any
    /// specialization of it.
    /// </summary>
    public static IReadOnlyList<int>? MethodWidths(
        IReadOnlyList<IMistType> typeArguments, IReadOnlyList<TypeParameter>? parameters)
    {
        if(parameters is null)
        {
            return null;
        }

        var widths = new List<int>();

        for(var i = 0; i < parameters.Count && i < typeArguments.Count; i++)
        {
            if(parameters[i].PackKind == TypePackKind.None)
            {
                continue;
            }

            if(typeArguments[i] is not LiftedType { Value: TypePackValue pack } || !Expand(pack, out var elements))
            {
                return null;
            }

            widths.Add(elements.Count);
        }

        return widths.Count == 0 ? null : widths;
    }

    public static string SpecializedArguments(
        IReadOnlyList<IMistType> typeArguments,
        IReadOnlyList<TypeParameter> parameters,
        Func<IMistType, string> emitType)
    {
        var written = new List<string>();

        for(var i = 0; i < parameters.Count && i < typeArguments.Count; i++)
        {
            if(parameters[i].PackKind != TypePackKind.None
                && typeArguments[i] is LiftedType { Value: TypePackValue pack }
                && Expand(pack, out var elements))
            {
                written.AddRange(elements.Select(emitType));
                continue;
            }

            if(!SlotRoutes.IsValueRouted(parameters[i]))
            {
                written.Add(DependentCarrierNames.SlotCarrier(parameters[i], typeArguments[i]) is { } carrier ? TypeNames.Of("", carrier) : emitType(typeArguments[i]));
            }
        }

        written.AddRange(SlotLift.Fillers(typeArguments, parameters).Select(emitType));
        return written.Count == 0 ? "" : $"<{string.Join(", ", written)}>";
    }

    /// <summary>
    /// The C# spelling, or null when this construction is not of a variadic family or one of its
    /// packs is still symbolic -- the latter being a reference from inside the family's own
    /// declaration, which the specialization already answers with its own parameters. The arguments
    /// are spelled only once the reference is known to be one: spelling a type can report a
    /// refusal, which a construction answered elsewhere would then report twice. A value-routed
    /// slot is written as the specialization declares it: the carrier of its anchor, or nothing.
    /// </summary>
    public static string? Emit(ConstructedType constructed, Func<IMistType, string> emitType, string? enclosing = null)
    {
        return Emit(constructed, emitType, enclosing, view: false);
    }

    public static string? EmitView(ConstructedType constructed, Func<IMistType, string> emitType, string? enclosing = null)
    {
        return Emit(constructed, emitType, enclosing, view: true);
    }

    private static string? Emit(ConstructedType constructed, Func<IMistType, string> emitType, string? enclosing, bool view)
    {
        if(constructed.Definition is not MistType definition
            || definition is not IHasTypeParameters generic)
        {
            return null;
        }

        var parameters = generic.TypeParametersList;
        var expanded = new Dictionary<int, List<IMistType>>();

        for(var i = 0; i < parameters.Count && i < constructed.TypeArguments.Count; i++)
        {
            if(parameters[i].PackKind == TypePackKind.None)
            {
                continue;
            }

            // A spread among the elements is the enclosing declaration's own pack, `Inner<TArgs...>` inside
            // `Outer<params TArgs>`, so only the specialization in scope says how wide it is.
            if(Elements(constructed.TypeArguments[i]) is not { } elements)
            {
                return null;
            }

            expanded[i] = [.. elements];
        }

        if(expanded.Count == 0)
        {
            return null;
        }

        var arguments = new List<string>();
        var widths = new List<int>();
        var whole = TypeNameEmitter.TakesWhole(constructed);

        for(var i = 0; i < parameters.Count && i < constructed.TypeArguments.Count; i++)
        {
            if(expanded.TryGetValue(i, out var elements))
            {
                widths.Add(elements.Count);
                arguments.AddRange(elements.Select(emitType));
            }
            else if((!view || !SlotRoutes.IsValueRouted(parameters[i])) && TypeNameEmitter.Spelled(constructed, i, whole) is { } argument)
            {
                arguments.Add(argument);
            }
        }

        var name = $"{MonomorphSet.SpecializedName(definition.Name, widths)}{(view ? SlotAnchors.ViewSuffix(definition) : "")}";
        var qualified = enclosing is null ? TypeNames.Of(NamespaceOf(definition), name) : $"{enclosing}.{name}";
        return arguments.Count == 0 ? qualified : $"{qualified}<{string.Join(", ", arguments)}>";
    }

    public static string NamespaceOf(MistType definition)
    {
        return definition is DeclaredType declared ? declared.NamespaceName : "";
    }
}