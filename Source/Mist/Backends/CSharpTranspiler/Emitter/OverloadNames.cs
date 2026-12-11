using System.Globalization;
using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The C# names of members of one name whose emitted parameter lists coincide (runtime-dependent-values design,
/// <em>Identity by value: overloads that differ only in a slot</em>). A slot the backend does not carry in the C#
/// type, a length or a value-routed dependent parameter, can leave two overloads with one C# signature. The binder
/// has already chosen between them, so each member of such a set is declared, and every reference to it is spelled,
/// under a name built from its own Mist signature and holding U+01C0, which no Mist member can be spelled with. A
/// member in no such set keeps its own name. The sets are found once, before anything is emitted, so a name never
/// depends on the scope a use is written in. In a name a letter or a digit stands for itself and every other character
/// for an escape that begins with an underscore, so two spellings never encode alike: a closing at 3 and one at -3
/// stay apart.
/// </summary>
internal sealed class OverloadNames : IDisposable
{
    private const string Mark = "ǀ";

    [ThreadStatic]
    private static OverloadNames? current;

    private readonly Dictionary<Method, string> names;
    private readonly Dictionary<object, string> markers;
    private readonly OverloadNames? outer;

    private OverloadNames(Dictionary<Method, string> names, Dictionary<object, string> markers, OverloadNames? outer)
    {
        this.names = names;
        this.markers = markers;
        this.outer = outer;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var types = SourceTypes.Of(model).OfType<MemberType>().ToList();
        var families = types.SelectMany(Families)
            .Concat(SourceTypes.ExtensionsOf(model).Select(block => (IEnumerable<Method>)block.MethodsList));

        return Enter(families, types);
    }

    public static IDisposable Enter(IEnumerable<IEnumerable<Method>> families, IEnumerable<MemberType>? types = null)
    {
        var names = new Dictionary<Method, string>(ReferenceEqualityComparer.Instance);
        var markers = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);

        foreach(var family in families)
        {
            foreach(var (method, name) in Coinciding(family))
            {
                names[method] = name;
            }
        }

        foreach(var type in types ?? [])
        {
            foreach(var (member, marker) in Discriminated(type))
            {
                markers[member] = marker;
            }
        }

        current = new OverloadNames(names, markers, current);
        return current;
    }

    public static string? Marker(object? member)
    {
        return member is null ? null : current?.markers.GetValueOrDefault(member);
    }

    public static string MarkerArgument(string marker)
    {
        return $"default({marker})";
    }

    public static string MarkerParameter(string marker)
    {
        return $"{marker} {Mark}";
    }

    public static void Emit(string outputDir, List<string> emittedFiles)
    {
        if(current is not { markers.Count: > 0 } table)
        {
            return;
        }

        var writer = new CSharpWriter();
        writer.WriteLine($"namespace {ConstructorConstraintInterfaces.Namespace};");

        foreach(var marker in table.markers.Values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            writer.WriteBlankLine();
            writer.WriteLine($"public readonly struct {marker[(marker.LastIndexOf('.') + 1)..]}");

            using(writer.Block())
            {
            }
        }

        var path = Path.Combine(outputDir, "__Overloads.g.cs");
        File.WriteAllText(path, writer.ToString());
        emittedFiles.Add(path);
    }

    private static IEnumerable<(object Member, string Marker)> Discriminated(MemberType type)
    {
        var constructors = type is ConcreteType concrete
            ? concrete.ConstructorsList.Where(constructor => constructor is { Modifiers.IsStatic: false, DeclarationNode: not null }).ToList()
            : [];

        var indexers = type.IndexersList.Where(indexer => indexer is { Modifiers.IsStatic: false, DeclarationNode: not null }).ToList();
        var sets = constructors.GroupBy(ValueRouteEmitter.Spelled, StringComparer.Ordinal)
            .Select(set => set.Select(constructor => ((object)constructor, MarkerName("New", type, constructor.ParametersList), constructors.IndexOf(constructor))).ToList())
            .Concat(indexers.GroupBy(indexer => string.Join(",", indexer.ParametersList.Select(ParameterKey)), StringComparer.Ordinal)
                .Select(set => set.Select(indexer => ((object)indexer, MarkerName("Index", type, indexer.ParametersList), indexers.IndexOf(indexer))).ToList()));

        foreach(var set in sets.Where(set => set.Count > 1))
        {
            foreach(var (member, name, ordinal) in set)
            {
                yield return (member, set.Count(other => other.Item2 == name) > 1 ? $"{name}{Mark}{ordinal.ToString(CultureInfo.InvariantCulture)}" : name);
            }
        }
    }

    private static string ParameterKey(Parameter parameter)
    {
        return RefKeywords.For(parameter.Modifier.IsRef, parameter.Modifier.IsReadonly) + ParameterEmitter.SpelledType(parameter, NativeSlotNullability.Declares(parameter));
    }

    private static string MarkerName(string kind, MemberType type, List<Parameter> parameters)
    {
        var name = string.Join(Mark, [kind, Encoded(type.FullyQualifiedName), .. parameters.Select(parameter => Encoded(TypeDisplay.Mist(parameter.Type)))]);
        return $"{ConstructorConstraintInterfaces.Namespace}.{Mark}{name}";
    }

    public void Dispose()
    {
        current = outer;
    }

    public static string? Of(Method? method)
    {
        var declared = method?.SourceDeclaration ?? method;
        return declared is null ? null : current?.names.GetValueOrDefault(declared);
    }

    private static IEnumerable<IEnumerable<Method>> Families(MemberType type)
    {
        yield return type.MethodsList;
        yield return type.OperatorsList;

        if(type is ConcreteType concrete)
        {
            yield return concrete.CastOperatorsList;
        }
    }

    public static string Spelled(Method method)
    {
        return Of(method) ?? IdentifierSpelling.Of(method.Name);
    }

    public static IEnumerable<(Method Method, string Name)> Coinciding(IEnumerable<Method> family)
    {
        foreach(var group in family.GroupBy(method => method is CastOperator ? "" : method.Name, StringComparer.Ordinal))
        {
            var declared = group.ToList();

            if(declared.Count < 2)
            {
                continue;
            }

            foreach(var set in declared.GroupBy(Key, StringComparer.Ordinal).Where(set => set.Count() > 1))
            {
                var named = set.Select(method => (Method: method, Name: Named(method))).ToList();
                var tied = named.GroupBy(each => each.Name, StringComparer.Ordinal).Where(alike => alike.Count() > 1).SelectMany(alike => alike).ToList();

                foreach(var (method, name) in named)
                {
                    yield return (method, tied.Exists(each => ReferenceEquals(each.Method, method))
                        ? $"{name}{Mark}{declared.IndexOf(method).ToString(CultureInfo.InvariantCulture)}"
                        : name);
                }
            }
        }
    }

    private static string Key(Method method)
    {
        return method is CastOperator conversion
            ? $"{ValueRouteEmitter.Spelled(conversion)}->{TypeNameEmitter.Emit(conversion.TargetType)}"
            : ValueRouteEmitter.Spelled(method);
    }

    public static string Named(Method method)
    {
        return string.Join(Mark, [method.Name, .. method.ParametersList.Select(parameter => Encoded(TypeDisplay.Mist(parameter.Type)))]);
    }

    public static string Encoded(string spelled)
    {
        var encoded = new StringBuilder(spelled.Length);

        foreach(var character in spelled)
        {
            _ = character switch
            {
                _ when char.IsLetterOrDigit(character) => encoded.Append(character),
                '_' => encoded.Append("__"),
                '<' => encoded.Append("_l"),
                '>' => encoded.Append("_g"),
                ',' => encoded.Append("_c"),
                ' ' => encoded.Append("_s"),
                '[' => encoded.Append("_a"),
                ']' => encoded.Append("_z"),
                '-' => encoded.Append("_n"),
                '.' => encoded.Append("_d"),
                '?' => encoded.Append("_q"),
                '(' => encoded.Append("_o"),
                ')' => encoded.Append("_e"),
                '|' => encoded.Append("_b"),
                _ => encoded.Append(CultureInfo.InvariantCulture, $"_u{(int)character:X4}"),
            };
        }

        return encoded.ToString();
    }
}