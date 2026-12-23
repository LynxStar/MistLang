using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The declarations <see cref="UnsafeReach"/> calls through, each declared once per conversion however often
/// the body reaches it. A member of a generic type is declared in an <see cref="AccessorHolder"/> over that
/// type's own parameters, for the reason given there, and called on the construction the body reaches --
/// unless that type is emitted per instantiation (<see cref="UnionSpecialization"/>), when the construction
/// is a closed C# type and is named directly.
/// </summary>
internal sealed class UnsafeAccessors(MemberType? home, string prefix, DiagnosticBag diagnostics, bool spellsOpen = false)
{
    private static string Attribute => $"[{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}({TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}";

    private readonly Dictionary<object, string> names = [];
    private readonly List<IReadOnlyList<string>> declarations = [];
    private readonly Dictionary<MemberType, List<(string Name, string[] Lines)>> holders = [];

    public IReadOnlyList<IReadOnlyList<string>> Declarations => declarations;

    public IEnumerable<AccessorHolder> Holders => holders.Select(
        holder => new AccessorHolder(HolderName(holder.Key), [.. HolderParameters(holder.Key)], [.. holder.Value.SelectMany(member => member.Lines)]));

    public string Field(Field field, IMistType owner, bool isReadonly = false)
    {
        return Storage(isReadonly ? (field, isReadonly) : field, field.Name, field.Name, field.Type, field.DeclaringType!, owner, field.Modifiers.IsStatic, isReadonly);
    }

    public string BackingField(Property property, IMistType owner)
    {
        return Storage(
            property, $"<{property.Name}>k__BackingField", property.Name, property.Type, property.DeclaringType!, owner, property.Modifiers.IsStatic);
    }

    public string Property(Property property, IMistType owner, bool isSetter)
    {
        var accessor = $"{(isSetter ? "set" : "get")}_{property.Name}";
        var kind = property.Modifiers.IsStatic ? "StaticMethod" : "Method";

        return Declare((property, isSetter), property.DeclaringType!, owner, accessor, (declaring, accessibility, name) =>
        [
            $"{Attribute}.{kind}, Name = \"{accessor}\")]",
            isSetter
                ? $"{accessibility} static extern void {name}({Target(declaring, property.Modifiers.IsStatic)}, {TypeNameEmitter.Emit(property.Type)} value);"
                : $"{accessibility} static extern {TypeNameEmitter.Emit(property.Type)} {name}({Target(declaring, property.Modifiers.IsStatic)});",
        ]);
    }

    public string Indexer(Indexer indexer, IMistType owner, bool isSetter)
    {
        var accessor = $"{(isSetter ? "set" : "get")}_{IndexerMetadataName.Of(indexer.DeclaringType!)}";
        return Declare((indexer, isSetter), indexer.DeclaringType!, owner, accessor, (declaring, accessibility, name) =>
        [
            $"{Attribute}.Method, Name = \"{accessor}\")]",
            isSetter
                ? $"{accessibility} static extern void {name}({Target(declaring, false)}, {ParameterEmitter.Emit(indexer.ParametersList, diagnostics, isIndexer: true)}, {TypeNameEmitter.Emit(indexer.Type)} value);"
                : $"{accessibility} static extern {TypeNameEmitter.Emit(indexer.Type)} {name}({Target(declaring, false)}, {ParameterEmitter.Emit(indexer.ParametersList, diagnostics, isIndexer: true)});",
        ]);
    }

    public string Suspending(object member, PropertyAccessor accessor, IMistType owner)
    {
        var (declared, modifiers, type, index, setter) = member is Property property
            ? (property.DeclaringType!, property.Modifiers, property.Type, [], property.Setter)
            : (((Indexer)member).DeclaringType!, ((Indexer)member).Modifiers, ((Indexer)member).Type, ((Indexer)member).ParametersList, ((Indexer)member).Setter);
        var name = AsyncAccessors.Name(member, accessor);

        return Declare((accessor, "suspending"), declared, owner, name.TrimStart('_'), (declaring, accessibility, accessorName) =>
        {
            var receiver = AsyncAccessorReceiver.ForPromoted(member, accessor, declaring as StructType);
            var isStatic = modifiers.IsStatic || receiver is not null;
            var parameters = AsyncAccessorEmitter.Parameters(receiver, index, ReferenceEquals(accessor, setter) ? type : null, diagnostics);
            return
            [
                $"{Attribute}.{(isStatic ? "StaticMethod" : "Method")}, Name = \"{name}\")]",
                $"{accessibility} static extern {Task(type)} {accessorName}({string.Join(", ", parameters.Prepend(Target(declaring, isStatic)))});",
            ];
        });
    }

    public string Factory(Constructor constructor, ConcreteType constructed, IMistType created)
    {
        return Declare((constructor, "suspending"), constructed, created, "new", (declaring, accessibility, name) =>
        [
            $"{Attribute}.StaticMethod, Name = \"{AsyncConstruction.Factory(constructor)}\")]",
            $"{accessibility} static extern {Task(Itself(declaring))} {name}({Target(declaring, isStatic: true)}, {ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor)});",
        ]);
    }

    private static string Task(IMistType result)
    {
        return $"{TypeNames.Of("System.Threading.Tasks.Task")}<{TypeNameEmitter.Emit(result)}>";
    }

    public string Method(Method method, IMistType owner, bool celled = false)
    {
        var isStatic = method.Modifiers.IsStatic || celled;
        var kind = isStatic ? "StaticMethod" : "Method";
        var typeParameters = method.TypeParametersList.Count == 0
            ? ""
            : $"<{string.Join(", ", method.TypeParametersList.Select(TypeNameEmitter.Emit))}>";

        return Declare(celled ? (method, "celled") : method, method.DeclaringType!, owner, method.Name, (declaring, accessibility, name) =>
        {
            var constraints = new CSharpWriter();
            ConstraintEmitter.Emit(method.TypeParametersList, constraints, liftSlots: true);
            var cell = celled ? $", {BodyEmitter.AsyncReceiverLoanType(RespelledGroups.OpenOwner(declaring), AsyncPromotion.Declaration(method))} {ReceiverSpelling.Carrier}" : "";
            var parameters = cell + (method.ParametersList.Count == 0 ? "" : ", " + ParameterEmitter.Emit(method.ParametersList, diagnostics, method: method));

            string[] lines =
            [
                $"{Attribute}.{kind}, Name = \"{UnionSpecialization.CollidingName(method, TypeNameEmitter.Closed(owner)) ?? OverloadNames.Of(method) ?? method.Name}\")]",
                $"{accessibility} static extern {MethodEmitter.EmitReturnType(method)} {name}{typeParameters}({Target(declaring, isStatic)}{parameters})",
                .. constraints.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd()),
            ];

            lines[^1] += ";";
            return lines;
        });
    }

    public string Constructor(
        Constructor constructor, ConcreteType constructed, IMistType created, bool preserveNativeDefaults = false)
    {
        return Declare(constructor, constructed, created, "new", (declaring, accessibility, name) =>
        {
            var marker = OverloadNames.Marker(constructor) is { } overload ? OverloadNames.MarkerParameter(overload) : "";
            var parameters = preserveNativeDefaults
                ? InitializerConstructors.Parameters(constructor, diagnostics)
                : ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor);
            var signature = string.Join(", ", new[] { marker, parameters }.Where(part => part.Length > 0));
            return
            [
                $"{Attribute}.Constructor)]",
                $"{accessibility} static extern {TypeNameEmitter.Emit(Itself(declaring))} {name}({signature});",
            ];
        });
    }

    public string Helper(string stem, Func<string, string[]> declaration)
    {
        return Declare(stem, stem, declaration);
    }

    private string Storage(object member, string storage, string memberName, IMistType type, MemberType declared, IMistType owner, bool isStatic, bool isReadonly = false)
    {
        return Declare(member, declared, owner, memberName, (declaring, accessibility, name) =>
        [
            $"{Attribute}.{(isStatic ? "StaticField" : "Field")}, Name = \"{storage}\")]",
            $"{accessibility} static extern ref {(isReadonly ? "readonly " : "")}{TypeNameEmitter.Emit(type)} {name}({Target(declaring, isStatic)});",
        ]);
    }

    private static string Target(MemberType declaring, bool isStatic)
    {
        var type = TypeNameEmitter.Emit(Itself(declaring));

        return declaring is StructType
            ? $"{(isStatic ? "" : "in ")}{type} __target"
            : $"{type}{(isStatic ? "?" : "")} __target";
    }

    /// <summary>
    /// C# structs do not inherit, so a struct declares its own copy of each instance member an ancestor gives it.
    /// The accessor targets that copy: targeting the ancestor would convert the receiver to a new value and lose
    /// every write.
    /// </summary>
    private static MemberType Holder(MemberType declared, IMistType owner)
    {
        return declared is StructType && (owner is ConstructedType construction ? construction.Definition : owner) is StructType holder ? holder : declared;
    }

    private static string[] Inherited(MemberType declared, MemberType holder, Func<string[]> declaration)
    {
        if(ReferenceEquals(declared, holder) || UnsafeReach.ClosedOwner(declared, Itself(holder)) is not ConstructedType ancestor)
        {
            return declaration();
        }

        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(ancestor));
        return declaration();
    }

    private static IMistType Itself(MemberType declaring)
    {
        var enclosing = declaring.DeclaringType is MemberType parent ? Itself(parent) as ConstructedType : null;
        return declaring.TypeParametersList.Count == 0 && enclosing is null
            ? declaring : new ConstructedType(declaring, declaring.TypeParametersList, enclosing);
    }

    internal static IEnumerable<TypeParameter> HolderParameters(MemberType declaring)
    {
        var enclosing = declaring.DeclaringType is MemberType parent ? HolderParameters(parent) : [];
        return enclosing.Concat(declaring.TypeParametersList).Concat(SlotLift.Synthesized(declaring));
    }

    internal static IEnumerable<string> HolderArguments(MemberType declaring, ConstructedType? construction)
    {
        var enclosing = declaring.DeclaringType is MemberType parent ? HolderArguments(parent, construction?.Enclosing) : [];
        var arguments = construction?.TypeArguments ?? declaring.TypeParametersList;
        return enclosing.Concat(arguments.Select((argument, ordinal) => TypeNameEmitter.EmitArgument(declaring, ordinal, argument)))
            .Concat(SlotLift.Fillers([.. arguments], declaring.TypeParametersList).Select(TypeNameEmitter.Emit));
    }

    private string Declare(object member, MemberType declared, IMistType owner, string stem, Func<MemberType, string, string, string[]> declaration)
    {
        owner = TypeNameEmitter.Closed(owner);
        var declaring = Holder(declared, owner);
        member = ReferenceEquals(declaring, declared) ? member : (member, declaring);

        if(!HolderParameters(declaring).Any())
        {
            return Declare(member, $"{AccessorHolder.Flat(declaring)}_{stem}", name => declare(home is null ? "internal" : "private", name));
        }

        if(owner is ConstructedType instance && UnionSpecialization.NameOf(instance) is not null)
        {
            using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(instance));
            return Declare((member, instance.FullyQualifiedName), $"{AccessorHolder.Flat(instance)}_{stem}", name => declare(home is null ? "internal" : "private", name));
        }

        if(!holders.TryGetValue(declaring, out var members))
        {
            members = [];
            holders[declaring] = members;
        }

        if(!names.TryGetValue(member, out var known))
        {
            known = $"__{stem}";

            for(var suffix = 2; members.Exists(declared => declared.Name == known); suffix++)
            {
                known = $"__{stem}_{suffix}";
            }

            names[member] = known;
            using var open = spellsOpen ? TypeNameEmitter.Unsubstituted() : null;
            members.Add((known, declare("public", known)));
        }

        return $"{HolderName(declaring)}<{string.Join(", ", HolderArguments(declaring, owner as ConstructedType))}>.{known}";

        string[] declare(string accessibility, string name)
        {
            return Inherited(declared, declaring, () => declaration(declaring, accessibility, name));
        }
    }

    private string Declare(object member, string stem, Func<string, string[]> declaration)
    {
        if(names.TryGetValue(member, out var known))
        {
            return known;
        }

        var name = $"__{prefix}_{stem}";

        for(var suffix = 2; names.ContainsValue(name); suffix++)
        {
            name = $"__{prefix}_{stem}_{suffix}";
        }

        names[member] = name;
        declarations.Add(declaration(name));

        return name;
    }

    private string HolderName(MemberType declaring)
    {
        var stem = $"__{prefix}_{AccessorHolder.Flat(declaring)}_Access";
        return home is null ? stem : AccessorHolder.NameFor(home, stem);
    }
}