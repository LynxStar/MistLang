using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Types;

internal sealed class TypeSpeller(ITypeReading reading, SpellingMode mode, Func<IConstructedType, int, string?>? written, ShownParameters? parameters)
{
    public string Spell(IMistType type, string? writtenArguments)
    {
        if(type is IQualifiedType lease)
        {
            return $"{reading.QualifierOf(lease.Ownership)} {Spell(lease.ReferentType, null)}";
        }

        if(type is IConstructedType constructed)
        {
            return Constructed(constructed, writtenArguments);
        }

        if(type is IUnionType union)
        {
            return string.Join(" | ", SpellEach(union.Constituents));
        }

        if(type is ITupleType tuple)
        {
            return $"({string.Join(", ", SpellEach(tuple.ElementTypes))})";
        }

        if(type is IFunctionType function)
        {
            return Function(function);
        }

        if(type is IRefinedType refined)
        {
            return Refined(refined);
        }

        if(type is ITypeParameter parameter)
        {
            return parameters?.Show(parameter) ?? TypeSpelling.StripArity(parameter.Name);
        }

        return reading.FormOf(type) switch
        {
            TypeForm.Declared => Declared(type),
            TypeForm.Value => type.Name,
            TypeForm.Pack when mode != SpellingMode.Structural => $"[{string.Join(", ", SpellEach(reading.ElementsOf(type)))}]",
            TypeForm.Captured => Spell(reading.DomainOf(type), null),
            TypeForm.Held => Spell(reading.DomainOf(type), null),
            TypeForm.UnknownValue => Spell(reading.DomainOf(type), null),
            TypeForm.Refinement => type.Name,
            TypeForm.Anonymous => type.FullyQualifiedName,
            TypeForm.MethodGroup => "method group",
            _ => TypeSpelling.StripArity(type.Name),
        };
    }

    private List<string> SpellEach(IReadOnlyList<IMistType> types)
    {
        var spelled = new List<string>();
        foreach(var each in types)
        {
            spelled.Add(Spell(each, null));
        }

        return spelled;
    }

    private string Constructed(IConstructedType constructed, string? writtenArguments)
    {
        if(constructed.Definition.FullyQualifiedName == "Standard.Array<,>" && constructed.TypeArguments.Count == 2)
        {
            var element = Spell(constructed.TypeArguments[0], null);
            return element + Rank(constructed);
        }

        if(constructed.Enclosing is IConstructedType enclosing)
        {
            var outer = Spell(enclosing, null);
            return $"{outer}.{Segment(constructed, writtenArguments)}";
        }

        var segment = Segment(constructed, writtenArguments);
        if(mode == SpellingMode.Qualified && reading.FormOf(constructed.Definition) == TypeForm.Declared)
        {
            return Qualify(constructed.Definition, segment);
        }

        return segment;
    }

    private string Function(IFunctionType function)
    {
        var spelled = SpellEach(function.ParameterTypes);
        spelled.Add(Spell(function.ReturnType, null));
        var purity = "";
        if(function.IsPure)
        {
            purity = "pure ";
        }

        return $"{purity}func<{string.Join(", ", spelled)}>";
    }

    private string Refined(IRefinedType refined)
    {
        if(reading.SpellsAsBase(refined))
        {
            return Spell(refined.BaseType, null);
        }

        var name = TypeSpelling.StripArity(refined.Name);
        var closing = WrittenClosing(refined);
        if(closing.Count == 0)
        {
            return name;
        }

        var spelled = new List<string>();
        foreach(var argument in closing)
        {
            spelled.Add(Slot(argument));
        }

        return $"{name}<{string.Join(", ", spelled)}>";
    }

    private List<IMistType> WrittenClosing(IRefinedType refined)
    {
        var closing = new List<IMistType>();
        foreach(var closed in reading.ClosedParametersOf(refined))
        {
            if(closed.DeclaringType is ITypeAlias alias)
            {
                foreach(var parameter in alias.TypeParameters)
                {
                    if(reading.ClosingOf(refined, parameter) is IMistType argument)
                    {
                        closing.Add(argument);
                    }
                    else
                    {
                        return new List<IMistType>();
                    }
                }

                return closing;
            }
        }

        return closing;
    }

    private string Declared(IMistType declared)
    {
        if(reading.ProjectionSourceOf(declared) is IMistType source)
        {
            return Spell(source, null);
        }

        var keyword = Keyword(declared);
        var segment = TypeSpelling.StripArity(keyword);
        if(mode == SpellingMode.Qualified && keyword == declared.Name)
        {
            return Qualify(declared, segment);
        }

        return segment;
    }

    private string Qualify(IMistType definition, string segment)
    {
        if(definition.DeclaringType is IMistType declaring)
        {
            return $"{Spell(declaring, null)}.{segment}";
        }

        var space = reading.NamespaceOf(definition);
        if(space.Length == 0)
        {
            return segment;
        }

        return $"{space}.{segment}";
    }

    // The inverse of the alias table in ScopeResolver.ResolveReservedAlias; an alias added there is added here.
    private string Keyword(IMistType declared)
    {
        if(reading.NamespaceOf(declared) != "Standard")
        {
            return declared.Name;
        }

        return declared.Name switch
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
            _ => declared.Name,
        };
    }

    private string Segment(IConstructedType constructed, string? writtenArguments)
    {
        if(reading.ProjectionSourceOf(constructed.Definition) is IMistType source)
        {
            return $"{TypeSpelling.StripArity(source.Name)}<{string.Join(", ", ProjectedArguments(constructed))}>";
        }

        var name = TypeSpelling.StripArity(constructed.Definition.Name);
        if(writtenArguments is string stated)
        {
            return name + stated;
        }

        var arguments = constructed.TypeArguments;
        if(arguments.Count == 0)
        {
            return name;
        }

        if(OmitsLength(constructed))
        {
            return $"{name}<{Spell(arguments[0], null)}>";
        }

        var spelled = new List<string>();
        for(var position = 0; position < arguments.Count; position++)
        {
            var argument = arguments[position];
            var isPack = mode != SpellingMode.Structural && reading.FormOf(argument) == TypeForm.Pack;
            if(isPack && IsUnbracketed(constructed.Definition, position))
            {
                spelled.AddRange(SpellEach(reading.ElementsOf(argument)));
            }
            else if(!isPack && TypeSpelling.IsSlot(constructed, position, reading))
            {
                spelled.Add(Stated(constructed, position) ?? Slot(argument));
            }
            else
            {
                spelled.Add(Spell(argument, null));
            }
        }

        return $"{name}<{string.Join(", ", spelled)}>";
    }

    private List<string> ProjectedArguments(IConstructedType constructed)
    {
        var inner = this;
        if(mode == SpellingMode.Qualified)
        {
            inner = new TypeSpeller(reading, SpellingMode.Source, written, parameters);
        }

        var ownership = reading.ProjectionModeOf(constructed.Definition);
        var spelled = new List<string>();
        for(var position = 0; position < constructed.TypeArguments.Count; position++)
        {
            var qualifier = "";
            if(IsProjected(constructed.Definition, position, ownership))
            {
                qualifier = reading.QualifierOf(ownership) + " ";
            }

            spelled.Add(qualifier + inner.Spell(constructed.TypeArguments[position], null));
        }

        return spelled;
    }

    private bool IsProjected(IMistType definition, int index, OwnershipKind ownership)
    {
        var parameters = reading.TypeParametersOf(definition);
        if(ownership != OwnershipKind.Unrestricted && index < parameters.Count)
        {
            return reading.ProjectedOwnershipOf(parameters[index]) is OwnershipKind projected && projected == ownership;
        }

        return false;
    }

    private bool OmitsLength(IConstructedType constructed)
    {
        if(mode == SpellingMode.Structural || constructed.TypeArguments.Count != 2)
        {
            return false;
        }

        var length = reading.FormOf(constructed.TypeArguments[1]);
        var definition = constructed.Definition.FullyQualifiedName;
        return (length == TypeForm.Unknown || length == TypeForm.UnknownValue)
            && (definition == "Standard.Span<,>" || definition == "Standard.ReadOnlySpan<,>")
            && Stated(constructed, 1) is null;
    }

    private bool IsUnbracketed(IMistType definition, int position)
    {
        return TypeSpelling.ParameterAt(definition, position, reading) is ITypeParameter parameter
            && reading.PackKindOf(parameter) == TypePackKind.Unbracketed;
    }

    private string? Stated(IConstructedType closing, int position)
    {
        if(closing.TypeArguments[position] is ITypeParameter parameter && parameters is ShownParameters shown)
        {
            return shown.Show(parameter);
        }

        if(written is Func<IConstructedType, int, string?> spell)
        {
            return spell(closing, position);
        }

        return null;
    }

    private string Slot(IMistType argument)
    {
        return SlotName(argument) ?? Spell(argument, null);
    }

    private string? SlotName(IMistType argument)
    {
        return reading.FormOf(argument) switch
        {
            TypeForm.Value => argument.Name,
            TypeForm.Pack => argument.Name,
            TypeForm.Refinement => argument.Name,
            TypeForm.Captured => reading.WrittenNameOf(argument),
            TypeForm.Held => reading.WrittenNameOf(argument),
            _ => null,
        };
    }

    private string Rank(IConstructedType array)
    {
        var length = array.TypeArguments[1];
        var spelled = Stated(array, 1) ?? SlotName(length);
        if(spelled is null && length is ITypeParameter parameter && reading.IsDependent(parameter))
        {
            spelled = Spell(length, null);
        }

        return $"[{spelled ?? ""}]";
    }
}