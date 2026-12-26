using System.Globalization;
using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The C# names of members of one name whose emitted parameter lists coincide, or that leave a slot out of theirs
/// beside another member C# would choose among (runtime-dependent-values design, <em>Identity by value: overloads
/// that differ only in a slot</em> and <em>a member C# would choose again</em>). A slot the backend does not carry in
/// the C# type, a length or a value-routed dependent parameter, can leave two overloads with one C# signature, or let
/// C# prefer an overload the binder refused at that slot. The binder has already chosen, so each such member is
/// declared, and every reference to it is spelled, under a name built from its own Mist signature and holding U+01C0,
/// which no Mist member can be spelled with. A member the binder can choose without the slot keeps its own name, and
/// C# chooses among those as the binder does. Operators are one family across the program, because C# looks for an
/// operator in the type of each operand. The sets are found once, before anything is emitted, so a name never
/// depends on the scope a use is written in. The copies of a generic method keep its own name, except one another copy of
/// its type reaches (<see cref="CopyReach"/>). In a name a letter or a digit stands for itself and every other character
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
    private readonly HashSet<Method> widened;
    private readonly OverloadNames? outer;

    private OverloadNames(Dictionary<Method, string> names, Dictionary<object, string> markers, HashSet<Method> widened, OverloadNames? outer)
    {
        this.widened = widened;
        this.names = names;
        this.markers = markers;
        this.outer = outer;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var types = EmittedSources.Types(model).OfType<MemberType>().ToList();

        return Enter(Families(types, SourceTypes.ExtensionsOf(model)), types, ErasedConstraints.Rechosen(model, types), CopyReach.Members().OfType<Method>().Where(CopyReach.IsRenamed));
    }

    public static IEnumerable<IEnumerable<Method>> Families(IReadOnlyList<MemberType> types, IEnumerable<ExtensionBlock> blocks)
    {
        return types.SelectMany(Families)
            .Append(types.SelectMany(type => type.OperatorsList))
            .Concat(blocks.Select(block => (IEnumerable<Method>)block.MethodsList));
    }

    public static IDisposable Enter(IEnumerable<IEnumerable<Method>> families, IEnumerable<MemberType>? types = null, IEnumerable<Method>? rechosen = null,
        IEnumerable<Method>? widened = null, Func<MemberType, IEnumerable<ConstructedType>>? copies = null)
    {
        copies ??= UnionSpecialization.InstancesOf;
        // C# overloads on no nullable annotation, so string and string? coincide.
        using var unannotated = TypeNameEmitter.Oblivious();
        var names = new Dictionary<Method, string>(ReferenceEqualityComparer.Instance);
        var markers = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        var equalityCollisions = new HashSet<Method>(ReferenceEqualityComparer.Instance);

        foreach(var family in families)
        {
            foreach(var (method, name) in Coinciding(family))
            {
                names[method] = name;
            }
        }

        foreach(var method in (types ?? []).SelectMany(type => ClosedAlike(type, Closings(type, copies))))
        {
            _ = names.TryAdd(method, Named(method));
        }

        foreach(var slot in (rechosen ?? []).Union((types ?? []).OfType<StructType>().SelectMany(SetApart), ReferenceEqualityComparer.Instance).Cast<Method>())
        {
            names[slot] = $"{names.GetValueOrDefault(slot) ?? Named(slot)}{Mark}{Encoded(slot.DeclaringType!.FullyQualifiedName)}";
        }

        foreach(var type in types ?? [])
        {
            foreach(var method in type is StructType structure ? PackedEmitter.EqualityCollisions(structure) : [])
            {
                _ = names.TryAdd(method, Named(method));
                _ = equalityCollisions.Add(method);
            }

            foreach(var (member, marker) in Discriminated(type, [.. Closings(type, copies)]))
            {
                markers[member] = marker;
            }

            foreach(var method in type is StructType { BaseType: not null } derived ? AbsorbedOverloads.Rechosen(derived) : [])
            {
                _ = names.TryAdd(method, Named(method));
            }
        }

        var renamed = new HashSet<Method>(widened ?? [], ReferenceEqualityComparer.Instance);
        renamed.UnionWith(equalityCollisions);

        foreach(var method in renamed)
        {
            _ = names.TryAdd(method, Named(method));
        }

        NameApartInherited([.. (types ?? []).OfType<StructType>().Where(type => type.BaseType is not null)], names);

        current = new OverloadNames(names, markers, renamed, current);
        return current;
    }

    public static string? Marker(object? member)
    {
        return member is null ? null : current?.markers.GetValueOrDefault(member);
    }

    public static string MarkerArgument(string marker)
    {
        return $"default({TypeNames.Of(marker)})";
    }

    public static string MarkerParameter(string marker)
    {
        return $"{TypeNames.Of(marker)} {Mark}";
    }

    public static void Emit(string outputDir, GeneratedFiles files)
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
        files.Add(path, writer.ToString());
    }

    private static IEnumerable<(object Member, string Marker)> Discriminated(MemberType type, List<TypeSubstitution> closings)
    {
        var constructors = type is ConcreteType concrete
            ? concrete.ConstructorsList.Where(constructor => constructor is { Modifiers.IsStatic: false, DeclarationNode: not null }).ToList()
            : [];

        var indexers = type.IndexersList.Where(indexer => indexer is { Modifiers.IsStatic: false, DeclarationNode: not null }).ToList();
        var marked = Marked(constructors, ValueRouteEmitter.Spelled, constructor => constructor.ParametersList, closings)
            .Select(constructor => ((object)constructor, MarkerName("New", type, constructor.ParametersList), constructors.IndexOf(constructor)))
            .Concat(Marked(indexers, indexer => string.Join(",", indexer.ParametersList.Select(ParameterKey)), indexer => indexer.ParametersList, closings)
                .Select(indexer => ((object)indexer, MarkerName("Index", type, indexer.ParametersList), indexers.IndexOf(indexer))))
            .ToList();

        foreach(var (member, name, ordinal) in marked)
        {
            yield return (member, marked.Count(other => other.Item2 == name) > 1
                ? $"{name}{Mark}{ordinal.ToString(CultureInfo.InvariantCulture)}"
                : name);
        }
    }

    private static List<T> Marked<T>(List<T> members, Func<T, string> spelled, Func<T, List<Parameter>> parameters, List<TypeSubstitution> closings)
        where T : class
    {
        if(members.Count < 2)
        {
            return [];
        }

        var coinciding = members.GroupBy(spelled, StringComparer.Ordinal).Where(set => set.Count() > 1).SelectMany(set => set).ToList();

        foreach(var closing in closings)
        {
            using var closed = TypeNameEmitter.Substituting(closing);
            coinciding.AddRange(members.GroupBy(member => Told(spelled(member)), StringComparer.Ordinal).Where(set => set.Count() > 1).SelectMany(set => set).ToList());
        }

        return [.. members.Where(member => parameters(member).Exists(parameter => ErasedSlots.Erases(parameter.Type))).Union<T>(coinciding, ReferenceEqualityComparer.Instance)];
    }

    internal static string ParameterKey(Parameter parameter)
    {
        return RefKeywords.For(parameter.Modifier.IsRef, parameter.Modifier.IsReadonly) + ParameterEmitter.SpelledType(parameter, NativeSlotNullability.Declares(parameter));
    }

    private static string MarkerName(string kind, MemberType type, List<Parameter> parameters)
    {
        var name = string.Join(Mark, [kind, Encoded(type.FullyQualifiedName), .. parameters.Select(parameter => Encoded(TypeDisplay.Structural(parameter.Type)))]);
        return $"{ConstructorConstraintInterfaces.Namespace}.{Mark}{name}";
    }

    public void Dispose()
    {
        current = outer;
    }

    public static string? Of(Method? method)
    {
        var declared = method?.SourceDeclaration ?? method;
        return declared is null ? null : current?.Distinct(declared) ?? declared.ConstraintOverloadName;
    }

    public static string Copied(Method method)
    {
        var declared = method.SourceDeclaration ?? method;
        return current?.widened.Contains(declared) == true ? current.names[declared] : method.Name;
    }

    public static string Answered(Method qualified, IMistType closing)
    {
        var construction = closing as ConstructedType;
        var slot = current is { names.Count: > 0 } table && (construction?.Definition ?? closing) is AbstractType contract
            ? contract.MethodsList.Find(candidate => candidate.Name == qualified.Name && table.names.ContainsKey(candidate)
                && SlotSignatures.Answers(candidate, qualified, TypeSubstitution.ForReceiver(construction), TypeSubstitution.Empty, interner: null))
            : null;

        return Of(slot) ?? qualified.Name;
    }

    // A conformance mapping's slot, closed at the abstract's arguments, is a copy that names no source declaration.
    private string? Distinct(Method method)
    {
        return names.GetValueOrDefault(method)
            ?? (names.Count > 0 && method is { DeclarationNode: { } node, DeclaringType: { } owner }
                && owner.MethodsList.Find(member => ReferenceEquals(member.DeclarationNode, node)) is { } declaration
                ? names.GetValueOrDefault(declaration)
                : null);
    }

    /// <summary>
    /// The methods of a type written once for each closing (<see cref="UnionSpecialization"/>) whose parameter lists coincide
    /// at one of them, as <c>Add(int)</c> and <c>Add(T)</c> do at <c>int</c>. The one member of such a set that fills a slot
    /// keeps its name, since that is the name C#, and a .NET interface, asks the type for. Where several fill slots none
    /// can, and each slot is answered explicitly. A name is one for the whole program, so a member named apart at one
    /// closing is named so at all of them.
    /// </summary>
    private static IEnumerable<Method> ClosedAlike(MemberType type, IEnumerable<TypeSubstitution> closings)
    {
        foreach(var closing in closings)
        {
            var sets = type.MethodsList.Where(method => method.ImplementedClosing is null)
                .GroupBy(method => $"{Unslotted(method)}`{method.TypeParametersList.Count}\n{ClosedKey(method, closing)}", StringComparer.Ordinal)
                .Where(alike => alike.Skip(1).Any());

            foreach(var alike in sets)
            {
                var filling = alike.Where(method => UnionSpecialization.FillsSlot(method, type)).ToList();

                foreach(var method in filling.Count == 1 ? alike.Except(filling) : alike)
                {
                    yield return method;
                }
            }
        }
    }

    private static IEnumerable<TypeSubstitution> Closings(MistType type, Func<MemberType, IEnumerable<ConstructedType>> copies)
    {
        for(var written = type; written is not null; written = written.DeclaringType)
        {
            foreach(var instance in written is MemberType member ? copies(member) : [])
            {
                yield return TypeSubstitution.ForReceiver(instance);
            }
        }
    }

    private static IEnumerable<IEnumerable<Method>> Families(MemberType type)
    {
        yield return type.MethodsList;

        if(type is ConcreteType concrete)
        {
            yield return concrete.CastOperatorsList;
        }

        if(type is StructType { BaseType: not null } derived)
        {
            yield return Absorbed(derived);
        }
    }

    private static IEnumerable<Method> Absorbed(StructType derived)
    {
        return ConformanceAnalyzer.ReceiverChain(derived)
            .SelectMany(link => link.Type.MethodsList.Where(method => method.ImplementedClosing is null))
            .GroupBy(method => $"{method.Name}\n{Key(method)}", StringComparer.Ordinal)
            .Where(alike => alike.DistinctBy(method => method.DeclaringType).Skip(1).Any() && alike.GroupBy(Named, StringComparer.Ordinal).All(same => same.Count() == 1))
            .SelectMany(alike => alike);
    }

    private static IEnumerable<Method> SetApart(StructType derived)
    {
        if(derived.BaseType is null)
        {
            return [];
        }

        var absorbed = ConformanceAnalyzer.ReceiverChain(derived)
            .SelectMany(link => link.Type.MethodsList.Where(method => method.ImplementedClosing is null).Select(method => (Method: method, link.Substitution)))
            .ToList();

        return absorbed.Where(entry => absorbed.Exists(other => other.Method.Name == entry.Method.Name
            && Unslotted(other.Method) == Unslotted(entry.Method)
            && InheritedConditions.SetApart(entry.Method, other.Method)
            && ClosedKey(entry.Method, entry.Substitution) == ClosedKey(other.Method, other.Substitution))).Select(entry => entry.Method);
    }

    private static string ClosedKey(Method method, TypeSubstitution substitution)
    {
        using var closed = TypeNameEmitter.Substituting(substitution);
        return Told(Key(method));
    }

    /// <summary>C# refuses two members that differ only in whether a reference is readonly, and Mist reads them as one signature too.</summary>
    private static string Told(string signature)
    {
        return signature.Replace(RefKeywords.For(isRef: true, isReadonly: true), RefKeywords.For(isRef: true, isReadonly: false), StringComparison.Ordinal);
    }

    /// <summary>
    /// A derived struct declares the overloads it inherits beside its own, so C# chooses among all of them as it does among
    /// one type's. A generic base's parameter is spelled there as the base clause closes it, so signatures that differ as
    /// declared can coincide, and two types can spell a parameter of each alike, where the declaring type tells them apart.
    /// </summary>
    private static void NameApartInherited(List<StructType> derived, Dictionary<Method, string> names)
    {
        var overloaded = derived.Select(type => Overloads(type).ToList()).ToList();

        foreach(var method in overloaded.SelectMany(sets => sets).SelectMany(Rechosen))
        {
            _ = names.TryAdd(method, Named(method));
        }

        var tied = overloaded.SelectMany(sets => sets)
            .SelectMany(set => set.Where(entry => names.ContainsKey(entry.Method)).GroupBy(entry => names[entry.Method], StringComparer.Ordinal))
            .Where(SpansTypes)
            .SelectMany(alike => alike.Select(entry => entry.Method))
            .ToHashSet<Method>(ReferenceEqualityComparer.Instance);

        foreach(var method in tied)
        {
            names[method] = $"{names[method]}{Mark}{Encoded(method.DeclaringType!.FullyQualifiedName)}";
        }
    }

    private static IEnumerable<IEnumerable<(Method Method, TypeSubstitution Closing)>> Overloads(StructType derived)
    {
        var flattened = new StructFlattener(new DiagnosticBag()).Flatten(derived);

        return flattened.Methods.Where(method => method.ImplementedClosing is null)
            .Select(method => (Method: method, TypeSubstitution.ForPath(receiver: null, flattened.MethodPaths.GetValueOrDefault(method), interner: null)))
            .GroupBy(entry => Unslotted(entry.Method), StringComparer.Ordinal)
            .Where(overloads => overloads.Skip(1).Any());
    }

    private static IEnumerable<Method> Rechosen(IEnumerable<(Method Method, TypeSubstitution Closing)> overloads)
    {
        return overloads.Where(entry => SpansTypes(overloads) && ErasedSlots.Rechosen(entry.Method))
            .Concat(overloads.GroupBy(entry => ClosedKey(entry.Method, entry.Closing), StringComparer.Ordinal).Where(alike => alike.Skip(1).Any()).SelectMany(alike => alike))
            .Select(entry => entry.Method);
    }

    private static bool SpansTypes(IEnumerable<(Method Method, TypeSubstitution Closing)> overloads)
    {
        return overloads.DistinctBy(entry => entry.Method.DeclaringType).Skip(1).Any();
    }

    public static string Spelled(Method method)
    {
        return UnionSpecialization.CopyOf(method) is { } copied
            ? UnionSpecialization.Name(method, copied)
            : Of(method) ?? IdentifierSpelling.Of(method.Name);
    }

    public static IEnumerable<(Method Method, string Name)> Coinciding(IEnumerable<Method> family)
    {
        foreach(var group in family.GroupBy(Rivals, StringComparer.Ordinal))
        {
            var declared = group.ToList();

            if(!declared.GroupBy(method => method is CastOperator ? "" : method.Name, StringComparer.Ordinal).Any(same => same.Count() > 1))
            {
                continue;
            }

            var coinciding = declared.GroupBy(method => $"{(method is CastOperator ? "" : method.Name)}\n{Key(method)}", StringComparer.Ordinal)
                .Where(set => set.Count() > 1)
                .SelectMany(set => set);
            var renamed = declared.Where(method => method is not CastOperator && ErasedSlots.Rechosen(method)).Union<Method>(coinciding, ReferenceEqualityComparer.Instance);
            var named = renamed.Select(method => (Method: method, Name: Named(method))).ToList();
            var tied = named.GroupBy(each => each.Name, StringComparer.Ordinal).Where(alike => alike.Count() > 1).SelectMany(alike => alike).ToList();

            foreach(var (method, name) in named)
            {
                yield return (method, tied.Exists(each => ReferenceEquals(each.Method, method))
                    ? $"{name}{Mark}{declared.IndexOf(method).ToString(CultureInfo.InvariantCulture)}"
                    : name);
            }
        }
    }

    private static string Rivals(Method method)
    {
        return method switch
        {
            CastOperator => "",
            Operator { Kind: OperatorKind.EqualEqual or OperatorKind.NotEqual } => "==",
            Operator { Kind: OperatorKind.LessThan or OperatorKind.GreaterThan } => "<",
            Operator { Kind: OperatorKind.LessThanOrEqual or OperatorKind.GreaterThanOrEqual } => "<=",
            _ => Unslotted(method),
        };
    }

    private static string Unslotted(Method method)
    {
        return method.ConstraintOverloadName ?? method.Name;
    }

    private static string Key(Method method)
    {
        return method is CastOperator conversion
            ? $"{ValueRouteEmitter.Spelled(conversion)}->{TypeNameEmitter.Emit(conversion.TargetType)}"
            : ValueRouteEmitter.Spelled(method);
    }

    public static string Named(Method method)
    {
        // A conversion's own name spells its target as Mist writes it, which need not be a C# identifier.
        var name = method is CastOperator ? Encoded(method.Name) : Unslotted(method);

        return method.ParametersList.Count == 0
            ? $"{name}{Mark}"
            : string.Join(Mark, [name, .. method.ParametersList.Select(parameter => Encoded(TypeDisplay.Structural(parameter.Type)))]);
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