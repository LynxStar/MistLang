using System.Globalization;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// No carrier or witness is spelled from the slot's domain, hence one Int128 integral witness: a
/// long-domain Base closed with 5 and the base of an int-domain Derived closed with 5 are one Mist
/// type, so they must be one C# type.
/// </summary>
internal static class DependentCarrierNames
{
    [ThreadStatic]
    private static IReadOnlyDictionary<TypeParameter, string>? parameterNames;

    [ThreadStatic]
    private static IReadOnlySet<string>? writerNames;

    /// <summary>
    /// A member written into <paramref name="writer"/> from another declaration can spell the writer's own type
    /// parameters, its declaration's being closed over them, so none of the member's own may hide one.
    /// </summary>
    public static IDisposable WritingInto(MemberType writer)
    {
        var enclosing = writerNames;
        writerNames = null;
        var names = new HashSet<string>(StringComparer.Ordinal);
        for(var type = writer; type is not null; type = type.DeclaringType as MemberType)
        {
            names.UnionWith(type.TypeParametersList.Select(Parameter));
        }

        writerNames = names;
        return new WriterNamesScope(enclosing);
    }

    public static IDisposable RenamingParameters(IReadOnlyDictionary<TypeParameter, string> names)
    {
        var enclosing = parameterNames;
        parameterNames = names;
        return new ParameterNamesScope(enclosing);
    }

    public static string? Keyword(IMistType domain)
    {
        return DependentDomains.Primitive(domain)?.FullyQualifiedName switch
        {
            "Standard.Int32" => "int",
            "Standard.UInt32" => "uint",
            "Standard.Int64" => "long",
            "Standard.UInt64" => "ulong",
            "Standard.Int16" => "short",
            "Standard.UInt16" => "ushort",
            "Standard.Byte" => "byte",
            "Standard.SByte" => "sbyte",
            "Standard.Boolean" => "bool",
            "Standard.Char" => "char",
            _ => null,
        };
    }

    /// <summary>
    /// A dependent parameter takes a <c>T</c> prefix because it becomes a C# TYPE parameter while its
    /// Mist name is also the static property carrying its value, and the two would otherwise be one
    /// identifier declared twice.
    /// </summary>
    public static string Parameter(TypeParameter parameter)
    {
        parameter = TypeParameterReach.Written(parameter);

        if(parameterNames?.TryGetValue(parameter, out var mappedName) == true)
        {
            return mappedName;
        }

        if(parameter is AssociatedType associated)
        {
            var lifted = SlotLift.Name(associated);
            if(parameterNames is not null)
            {
                foreach(var (candidate, renamed) in parameterNames)
                {
                    if(candidate is AssociatedType slot && ReferenceEquals(slot.Receiver, associated.Receiver) && SlotLift.Name(slot) == lifted)
                    {
                        return renamed;
                    }
                }
            }

            return lifted;
        }

        if(parameter is PackElementType element && Monomorph.InScope()?.Element(element.Pack, element.Index) is TypeParameter specialized)
        {
            return specialized.Name;
        }

        var name = DeclaredParameter(parameter);
        var enclosing = parameter.DeclaringType as MemberType;
        if(parameter.DeclaringMethod is null)
        {
            enclosing = enclosing?.TypeParametersList.Contains(parameter) == true ? enclosing.DeclaringType as MemberType : null;
        }

        var shadowed = false;
        var depth = 0;
        for(var outer = enclosing; outer is not null; outer = outer.DeclaringType as MemberType)
        {
            shadowed |= outer.TypeParametersList.Any(ancestor => DeclaredParameter(ancestor) == name);
            depth++;
        }

        // A nested declaration must still be able to spell its enclosing construction after shadowing a parameter.
        var spelled = shadowed || (!parameter.IsDependent && NamesAbsorbedMember(parameter)) ? IdentifierSpelling.Generated("T", $"{depth}_{parameter.Ordinal}") : name;
        return parameter.DeclaringMethod is not null && writerNames?.Contains(spelled) == true ? IdentifierSpelling.Generated(spelled, "own") : spelled;
    }

    /// <summary>
    /// C# lets no type declare a member named like its own type parameter or its own value property. A type is given members
    /// it does not declare, a base struct's by flattening and an abstract's defaults, and in Mist each stays its declarer's.
    /// </summary>
    internal static bool NamesAbsorbedMember(TypeParameter parameter)
    {
        return parameter is { DeclaringMethod: null, DeclaringType: ConcreteType type }
            && (TakesDefault(type.BaseAbstractTypes, parameter.Name)
                || (type is StructType { BaseType: not null } derived && DefaultSynthesis.FlattenedAncestors(derived).Exists(link =>
                    link.Ancestor.MethodsList.Exists(method => method.Name == parameter.Name)
                    || link.Ancestor.PropertiesList.Exists(property => property.Name == parameter.Name)
                    || link.Ancestor.FieldsList.Exists(field => field.Name == parameter.Name))));
    }

    private static bool TakesDefault(IReadOnlyList<IMistType> bases, string name)
    {
        foreach(var each in bases)
        {
            if(((each as ConstructedType)?.Definition ?? each) is AbstractType definition
                && (definition.MethodsList.Exists(method => method.Body is not null && method.Name == name) || TakesDefault(definition.BaseAbstractTypes, name)))
            {
                return true;
            }
        }

        return false;
    }

    private static string DeclaredParameter(TypeParameter parameter)
    {
        return parameter.IsDependent && !parameter.IsPack ? $"T{parameter.Name}" : IdentifierSpelling.Of(parameter.Name);
    }

    /// <summary>
    /// A carrier-routed parameter is bound to a carrier struct rather than to the value itself, so its
    /// value is the witness's static member.
    /// </summary>
    public static string? ValueRead(IMistType type)
    {
        if(type is LiftedType closing)
        {
            return Keyword(closing.Type) is { } closingKeyword && DependentDomains.KindOfValue(closing.Value) is not null
                ? $"(({closingKeyword}){Literal(closing.Value)})"
                : null;
        }

        if(type is not TypeParameter { IsDependent: true, IsPack: false, Domain: { } domain } parameter)
        {
            return null;
        }

        if(SlotRoutes.IsValueRouted(parameter))
        {
            return SlotReach.Read(parameter);
        }

        return TypeNameEmitter.Closed(parameter) switch
        {
            LiftedType lifted => ValueOf(lifted, domain),
            TypeParameter { IsDependent: true, IsPack: false, Domain: { } closedDomain } closed when !ReferenceEquals(closed, parameter)
                => SlotRoutes.IsValueRouted(closed) ? SlotReach.Read(closed) : CarrierRead(closed, closedDomain),
            _ => CarrierRead(parameter, domain),
        };
    }

    private static string CarrierRead(TypeParameter parameter, IMistType domain)
    {
        return DependentDomains.Primitive(domain) is { } primitive && DependentDomains.KindOf(primitive) == DependentKind.Integral
            ? $"(({Keyword(domain)}){Parameter(parameter)}.Value)"
            : $"{Parameter(parameter)}.Value";
    }

    public static string? ValueOf(IMistType supplied, IMistType domain)
    {
        return supplied is LiftedType lifted && Keyword(domain) is { } keyword && DependentDomains.KindOfValue(lifted.Value) is not null
            ? $"(({keyword}){Literal(lifted.Value)})"
            : ValueRead(supplied);
    }

    public static string? ValueProperty(TypeParameter parameter)
    {
        return parameter is { ValueProperty: not null, Domain: { } domain } && Keyword(domain) is { } keyword && ValueRead(parameter) is { } read
            ? $"public static {keyword} {ValuePropertyName(parameter)} => {read};"
            : null;
    }

    public static string ValuePropertyName(TypeParameter parameter)
    {
        return NamesAbsorbedMember(parameter) ? IdentifierSpelling.Generated(parameter.Name, "value") : IdentifierSpelling.Of(parameter.Name);
    }

    public static string? Witness(IMistType domain)
    {
        return DependentDomains.Primitive(domain) is { } primitive ? Witness(DependentDomains.KindOf(primitive)) : null;
    }

    public static string? WitnessType(DependentKind? kind)
    {
        return kind switch
        {
            DependentKind.Integral => TypeNames.Of("System.Int128"),
            DependentKind.Bool => "bool",
            DependentKind.Char => "char",
            _ => null,
        };
    }

    /// <summary>
    /// The struct carrying one value, named so that distinct values never collide: a negative
    /// number takes a <c>Neg</c> prefix because <c>-</c> is not an identifier character, and a char
    /// is spelled in hex ALWAYS rather than only when it is unprintable. The spec's readable form
    /// maps <c>'x'</c> and <c>'X'</c> to one name, and two dependent values sharing a carrier are
    /// two types silently becoming one. Nothing reads this C#, so the trade costs nothing.
    /// </summary>
    public static string? Carrier(object value)
    {
        return DependentDomains.KindOfValue(value) is null ? null : $"Const_{ValuePart(value)}";
    }

    public static string? SlotCarrier(TypeParameter parameter, IMistType argument)
    {
        return argument is LiftedType lifted && parameter.Domain is { } domain ? Carrier(domain, lifted) : null;
    }

    public static string? Carrier(IMistType domain, LiftedType lifted)
    {
        return DependentDomains.Primitive(domain) is { } primitive && DependentDomains.KindOf(primitive) == DependentDomains.KindOfValue(lifted.Value)
            ? Carrier(lifted.Value)
            : null;
    }

    public static string Literal(object value)
    {
        return value switch
        {
            bool flag => flag ? "true" : "false",
            char character => $"'\\u{(int)character:x4}'",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0",
        };
    }

    public static string? Witness(DependentKind? kind)
    {
        return kind switch
        {
            DependentKind.Integral => "IConstIntegral",
            DependentKind.Bool => "IConstBool",
            DependentKind.Char => "IConstChar",
            _ => null,
        };
    }

    private static string ValuePart(object value)
    {
        switch(value)
        {
            case bool flag:
                return flag ? "True" : "False";

            case char character:
                return $"Char_0x{(int)character:x4}";

            default:
                var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0";
                return text.StartsWith('-') ? $"Neg{text[1..]}" : text;
        }
    }

    private sealed class WriterNamesScope(IReadOnlySet<string>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            writerNames = enclosing;
        }
    }

    private sealed class ParameterNamesScope(IReadOnlyDictionary<TypeParameter, string>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            parameterNames = enclosing;
        }
    }
}