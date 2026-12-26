using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// Renders a type as Mist source spells it, for diagnostics. <see cref="IMistType.Name"/> is a
/// structural name built for identity: it reports a primitive by its Standard name and carries a
/// generic definition's arity marker, so a diagnostic using it names a type the user never wrote.
/// </summary>
internal static class TypeDisplay
{
    private delegate string? Spelling(IMistType argument, ConstructedType? closing, int ordinal);

    public static string Mist(IMistType type)
    {
        return Mist(type, spell: null);
    }

    public static string Mist(IMistType type, Func<ConstructedType, int, string?>? spell)
    {
        return Render(Read(type), spell is null ? null : (_, closing, ordinal) => closing is null ? null : spell(closing, ordinal));
    }

    /// <summary>
    /// The spelling that emitted names and overload grouping are keyed by. It keeps an erased span length and a
    /// pack's structural name, so correcting how a message spells either cannot rename or regroup a member.
    /// </summary>
    public static string Structural(IMistType type)
    {
        return Render(Read(type), spell: null, structural: true);
    }

    public static string QualifiedMist(IMistType type, string? writtenArguments)
    {
        return Render(Read(type), spell: null, qualified: true, writtenArguments);
    }

    /// <summary>
    /// The types of one message, spelled as <see cref="Mist(IMistType)"/> spells them except where two
    /// distinct type parameters it shows share a name -- an enclosing method's <c>T</c> beside the callee's --
    /// which are then named with their declaration, <c>T of method Api.Pick</c>. Where that still reads
    /// alike, as for two overloads' <c>T</c>, the declaration is spelled in full: the method's parameter
    /// types, the type's namespace. Only the parameters actually shown count.
    /// </summary>
    public static IReadOnlyList<string> Distinguished(IReadOnlyList<IMistType> types)
    {
        var shown = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var plain = types.Select(type => Render(Read(type), (parameter, _, _) =>
        {
            if(parameter is TypeParameter declared)
            {
                _ = shown.Add(declared);
            }

            return null;
        })).ToList();
        var labels = shown.GroupBy(parameter => parameter.Name).Where(named => named.Count() > 1).SelectMany(named => named)
            .ToDictionary<TypeParameter, TypeParameter, string>(parameter => parameter, parameter => Declared(parameter, detailed: false),
                ReferenceEqualityComparer.Instance);

        foreach(var tied in labels.GroupBy(label => label.Value).Where(alike => alike.Count() > 1).SelectMany(alike => alike).ToList())
        {
            labels[tied.Key] = Declared(tied.Key, detailed: true);
        }

        return labels.Count == 0
            ? plain
            : [.. types.Select(type => Render(Read(type), (parameter, _, _) => parameter is TypeParameter declared ? labels.GetValueOrDefault(declared) : null))];
    }

    /// <summary>
    /// True when the type is a slot's argument standing alone, or holds a capture or <c>unknown</c>
    /// outside a slot: the type of a member declared by the dependent parameter, <c>meter.Value</c> on
    /// <c>public N Value</c>, which a program sees as the slot's domain. <c>string s = meter.Value;</c>
    /// is refused for an <c>int</c>, not for the <c>4</c> or the <c>n</c> the meter was closed with. A
    /// read of the slot itself, <c>ring.Capacity</c>, is typed by the slot's domain and never reaches
    /// here. Inside a slot the argument is the value itself and is spelled as written; so is a literal
    /// inside any other type, where the source could have written it and the model cannot tell that
    /// from a member's value inferred into the position.
    /// </summary>
    public static bool HoldsSlotRead(IMistType type)
    {
        return type is LiftedType { Value: not TypePackValue } || HoldsValue(type);
    }

    private static bool HoldsValue(IMistType type)
    {
        return type switch
        {
            CapturedValue or UnknownValueType => true,
            ConstructedType constructed => constructed.TypeArguments.Where((argument, position) => !IsSlot(constructed, position) && HoldsValue(argument)).Any()
                || (constructed.Enclosing is { } enclosing && HoldsValue(enclosing)),
            UnionType union => union.Constituents.Any(HoldsValue),
            ITupleType tuple => tuple.ElementTypes.Any(HoldsValue),
            FunctionType function => function.ParameterTypes.Any(HoldsValue) || HoldsValue(function.ReturnType),
            RefinedType refined when refined.IsAnonymous || refined.IsSubstituted => HoldsValue(refined.BaseType),
            _ => false,
        };
    }

    private static IMistType Read(IMistType type)
    {
        return type is LiftedType { Value: not TypePackValue } lifted ? lifted.Type : type;
    }

    private static string Render(IMistType type, Spelling? spell, bool qualified = false, string? writtenArguments = null, bool structural = false)
    {
        string mist(IMistType inner)
        {
            return Render(inner, spell, qualified, structural: structural);
        }

        return type switch
        {
            IQualifiedType lease => $"{QualifiedType.Spelling(lease.Ownership)} {mist(lease.ReferentType)}",
            LiftedType { Value: not TypePackValue } lifted => lifted.Name,
            LiftedType { Value: TypePackValue pack } when !structural => $"[{string.Join(", ", pack.Elements.Select(mist))}]",
            CapturedValue captured => mist(captured.Domain),
            ParameterValue held => mist(held.Domain),
            RefinementArgument refinement => refinement.Name,
            UnknownValueType unknownValue => mist(unknownValue.Domain),

            // Before the general constructed case: an array is spelled with a rank suffix, not as
            // the Standard.Array<,> it is represented by, and its second argument is a length
            // rather than a type -- so the general case would render `int[]` as `Array<int, int>`.
            ConstructedType array when IsArray(array) => $"{mist(array.TypeArguments[0])}{Rank(array, spell, mist)}",
            ConstructedType { Enclosing: { } enclosing } nested => $"{mist(enclosing)}.{Segment(nested, spell, mist, writtenArguments, structural)}",
            ConstructedType { Definition: DeclaredType definition } constructed when qualified =>
                Qualify(definition, Segment(constructed, spell, mist, writtenArguments, structural), mist),
            ConstructedType constructed => Segment(constructed, spell, mist, writtenArguments, structural),
            UnionType union => string.Join(" | ", union.Constituents.Select(mist)),
            TupleType tuple => $"({string.Join(", ", tuple.ElementTypes.Select(mist))})",
            NamedTupleType named => $"({string.Join(", ", named.ElementTypes.Select(mist))})",
            FunctionType function => $"{(function.IsPure ? "pure " : string.Empty)}func<{string.Join(", ", function.TypeArgumentsInSourceOrder().Select(mist))}>",
            AnonymousType anonymous => anonymous.FullyQualifiedName,
            RefinedType refined when refined.IsAnonymous || refined.IsSubstituted => mist(refined.BaseType),
            RefinedType refined when WrittenClosing(refined) is { Count: > 0 } written =>
                $"{MistType.StripArity(refined.Name)}<{string.Join(", ", written.Select(argument => Slot(argument, mist)))}>",
            TypeParameter parameter when spell?.Invoke(parameter, null, parameter.Ordinal) is { } spelled => spelled,
            MethodGroupType => "method group",
            ClassType { ProjectionSource: { } source } => mist(source),
            DeclaredType declared when qualified && Keyword(declared) == declared.Name => Qualify(declared, MistType.StripArity(declared.Name), mist),
            _ => MistType.StripArity(Keyword(type)),
        };
    }

    private static string Qualify(DeclaredType definition, string segment, Func<IMistType, string> render)
    {
        return definition switch
        {
            { DeclaringType: { } declaring } => $"{render(declaring)}.{segment}",
            { NamespaceName.Length: > 0 } => $"{definition.NamespaceName}.{segment}",
            _ => segment,
        };
    }

    private static string Written(ConstructedType closing, int ordinal, Spelling? spell, Func<IMistType, string> render)
    {
        var argument = closing.TypeArguments[ordinal];

        return spell?.Invoke(argument, closing, ordinal) ?? Slot(argument, render);
    }

    private static string Slot(IMistType argument, Func<IMistType, string> render)
    {
        return argument switch
        {
            LiftedType lifted => lifted.Name,
            CapturedValue captured => captured.WrittenName,
            ParameterValue held => held.Parameter.Name,
            RefinementArgument refinement => refinement.Name,
            _ => render(argument),
        };
    }

    private static IReadOnlyList<IMistType> WrittenClosing(RefinedType refined)
    {
        return refined.Closing.Keys.Select(parameter => parameter.DeclaringType).OfType<TypeAlias>().FirstOrDefault() is { TypeParametersList: var parameters }
            && parameters.TrueForAll(refined.Closing.ContainsKey)
                ? [.. parameters.Select(parameter => refined.Closing[parameter])]
                : [];
    }

    private static bool IsSlot(ConstructedType constructed, int position)
    {
        return constructed.Definition is IHasTypeParameters { TypeParametersList: var parameters }
            && parameters.Find(parameter => parameter.Ordinal == position) is { IsDependent: true, IsPack: false };
    }

    private static string Declared(TypeParameter parameter, bool detailed)
    {
        var declaration = parameter switch
        {
            { DeclaringMethod: { } method } => DeclaredBy(method, detailed),
            { DeclaringType: { } type } => $"type {MistType.StripArity(detailed ? type.FullyQualifiedName : type.Name)}",
            { Scope: ExtensionScope { Block: { } block } } =>
                $"extension({(block.ResolvedReceiverType is { } receiver ? Mist(receiver) : "")} {block.ReceiverParameterName})",
            _ => null,
        };
        var name = MistType.StripArity(parameter.Name);

        return declaration is null ? name : $"{name} of {declaration}";
    }

    private static string DeclaredBy(Method method, bool detailed)
    {
        var kind = (method.DeclaringBlock ?? (method.Scope?.Parent as ExtensionScope)?.Block) is null ? "method" : "extension method";
        var owner = method.DeclaringType is { } type ? $"{MistType.StripArity(detailed ? type.FullyQualifiedName : type.Name)}." : "";
        var signature = detailed ? $"({string.Join(", ", method.ParametersList.Select(parameter => Mist(parameter.Type)))})" : "";

        return $"{kind} {owner}{method.Name}{signature}";
    }

    /// <summary>
    /// Mirrors the alias table in <c>ScopeResolver.ResolveReservedAlias</c>, the mapping in the other
    /// direction.
    /// </summary>
    private static string Keyword(IMistType type)
    {
        if(type is not DeclaredType { NamespaceName: "Standard" })
        {
            return type.Name;
        }

        return type.Name switch
        {
            "Int32" => "int",
            "UInt32" => "uint",
            "Int64" => "long",
            "UInt64" => "ulong",
            "Int16" => "short",
            "UInt16" => "ushort",
            "Byte" => "byte",
            "SByte" => "sbyte",
            "Single" => "float",
            "Double" => "double",
            "Decimal" => "decimal",
            "Boolean" => "bool",
            "Char" => "char",
            "String" => "string",
            "Regex" => "regex",
            "Void" => "void",
            _ => type.Name,
        };
    }

    private static string Segment(ConstructedType constructed, Spelling? spell, Func<IMistType, string> render, string? writtenArguments, bool structural)
    {
        if(constructed.Definition is ClassType { ProjectionSource: { } source } variant)
        {
            var args = constructed.TypeArguments.Select((arg, index) => variant.ProjectionMode != OwnershipKind.Unrestricted && index < variant.TypeParametersList.Count
                && variant.TypeParametersList[index].ProjectedOwnership == variant.ProjectionMode
                ? $"{QualifiedType.Spelling(variant.ProjectionMode)} {Render(arg, spell, structural: structural)}" : Render(arg, spell, structural: structural));
            return $"{MistType.StripArity(source.Name)}<{string.Join(", ", args)}>";
        }

        var name = MistType.StripArity(constructed.Definition.Name);

        if(writtenArguments is not null)
        {
            return name + writtenArguments;
        }

        if(!structural && constructed.TypeArguments is [var element, UnknownType or (UnknownValueType and not RefinementArgument)]
            && (constructed.Definition.FullyQualifiedName == WellKnownTypes.Span.FullyQualifiedName
                || constructed.Definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName)
            && spell?.Invoke(constructed.TypeArguments[1], constructed, 1) is null)
        {
            return $"{name}<{render(element)}>";
        }

        if(!structural && constructed.Definition is IHasTypeParameters { TypeParametersList: var parameters }
            && constructed.TypeArguments.Any(argument => argument is LiftedType { Value: TypePackValue }))
        {
            var arguments = new List<string>();
            for(var i = 0; i < constructed.TypeArguments.Count; i++)
            {
                var argument = constructed.TypeArguments[i];
                if(argument is LiftedType { Value: TypePackValue pack })
                {
                    var items = pack.Elements.Select(render);
                    if(parameters.Find(parameter => parameter.Ordinal == i)?.PackKind == TypePackKind.Unbracketed)
                    {
                        arguments.AddRange(items);
                    }
                    else
                    {
                        arguments.Add($"[{string.Join(", ", items)}]");
                    }
                }
                else
                {
                    arguments.Add(IsSlot(constructed, i) ? Written(constructed, i, spell, render) : render(argument));
                }
            }

            return $"{name}<{string.Join(", ", arguments)}>";
        }

        return constructed.TypeArguments.Count == 0
            ? name
            : $"{name}<{string.Join(", ", constructed.TypeArguments.Select((argument, position) => IsSlot(constructed, position) ? Written(constructed, position, spell, render) : render(argument)))}>"
            ;
    }

    private static bool IsArray(ConstructedType constructed)
    {
        return constructed.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            && constructed.TypeArguments.Count == 2
            ;
    }

    /// <summary>
    /// The rank suffix for an array of the given length: <c>[5]</c>, <c>[n]</c> or <c>[N]</c> for a length
    /// the source stated as a literal, a capture or a dependent parameter, <c>[]</c> for one it did not.
    /// </summary>
    private static string Rank(ConstructedType array, Spelling? spell, Func<IMistType, string> render)
    {
        var length = array.TypeArguments[1];
        if(spell?.Invoke(length, array, 1) is { } spelled)
        {
            return $"[{spelled}]";
        }

        return length switch
        {
            LiftedType lifted => $"[{lifted.Name}]",
            CapturedValue captured => $"[{captured.WrittenName}]",
            ParameterValue held => $"[{held.Parameter.Name}]",
            RefinementArgument refinement => $"[{refinement.Name}]",
            TypeParameter { IsDependent: true } parameter => $"[{render(parameter)}]",
            _ => "[]",
        };
    }
}