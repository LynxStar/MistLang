using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Bare storage holds its element type's declared default, which C# zero-fills. An element is filled with its
/// default at the allocation where the body can write it, which a struct that only mentions a type parameter
/// allows; one that holds a type parameter reads <c>MistDefault</c>, a static holder per closed type, rather than a
/// witness, because a stored witness would make a stampable struct managed and unfit for <c>stackalloc</c>. The
/// holder answers from what the place that writes a type registers for it (<see cref="WrittenStamps"/>): a closed
/// type the generated registrar can name is listed there, and any other is registered by the body that writes it
/// (<see cref="StampVisibility"/>), in terms of that body's type parameters, so the CLR closes the registration as
/// it closes the body. The CLR zero answers for the rest. A struct holding a value-routed one is registered though it declares no default, since the
/// zero loses the slot, unless it mentions the closing itself: closings that share a C# type share a holder, so
/// <see cref="ClosingWitnesses"/> stamps those and leaves every other type to the holder.
/// </summary>
internal static class StorageStamping
{
    [ThreadStatic]
    private static ProgramModelClass? program;

    [ThreadStatic]
    private static List<IMistType>? open;

    [ThreadStatic]
    private static List<IMistType>? witnessed;

    [ThreadStatic]
    private static List<IMistType>? statics;

    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static Dictionary<IMistType, HashSet<TypeParameter>>? written;

    [ThreadStatic]
    private static IReadOnlyList<IMistType>? placed;

    [ThreadStatic]
    private static WrittenStamps? stamps;

    [ThreadStatic]
    private static Dictionary<object, IReadOnlyList<IMistType>>? bodies;

    [ThreadStatic]
    private static JointClosings? reach;

    public static IDisposable Enter(ProgramModelClass model)
    {
        program = model;
        open = null;
        witnessed = null;
        statics = null;
        used = false;
        written = null;
        placed = null;
        stamps = null;
        bodies = null;
        reach = null;
        return new Scope();
    }

    public static bool Used()
    {
        return program is not null && used;
    }

    public static (string Helper, string? Value)? Fill(IMistType elementType, bool onStack)
    {
        var closed = TypeNameEmitter.Closed(elementType);
        var helper = onStack ? $"{TypeNames.Of("MistStamp")}.Span" : $"{TypeNames.Of("MistStamp")}.Array";

        if(DeclaredZero.Holds(closed) || HoldsReference(closed, depth: 0))
        {
            return null;
        }

        if(TypeParameterReach.Collect(closed).Count > 0 && !Supplies(closed))
        {
            (open ??= []).Add(closed);
            used = true;
            return (helper, null);
        }

        if((Declared(closed) ?? StructStamp.OfFields(closed)) is not { } value)
        {
            return null;
        }

        used = true;
        return (helper, value);
    }

    public static bool Supplies(IMistType elementType)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(elementType));
        return TypeParameterReach.Collect(closed).Count > 0 && !DeclaredZero.Holds(closed) && Writes(closed);
    }

    private static bool Writes(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)) switch
        {
            ITupleType tuple => TypeNameEmitter.Expand(tuple.ElementTypes).All(Writes),
            var part when TypeParameterReach.Collect(part).Count == 0 => true,
            var part => DefaultSynthesis.DeclarationWithDefault(part) is StructType && DefaultSynthesis.Expression(part) is not null,
        };
    }

    public static bool IsHeld(IMistType part)
    {
        return TypeParameterReach.Collect(part).Count > 0 && Stampability.IsStampable(part);
    }

    public static string Held(IMistType part)
    {
        (open ??= []).Add(part);
        used = true;
        return $"{TypeNames.Of("MistDefault")}<{TypeNameEmitter.Emit(part)}>.Value";
    }

    public static void ReadsUnwitnessed(TypeParameter element)
    {
        (witnessed ??= []).Add(element);
        used = true;
    }

    /// <summary>
    /// Static storage starts from the zero, not from a declared default, unless the zero would lose a slot. Its type
    /// parameter need not be stampable, so every closing is followed.
    /// </summary>
    public static void ReadsStatic(TypeParameter type)
    {
        (statics ??= []).Add(type);
        used |= SlotRoutes.RoutesAny;
    }

    public static string? RegisteredStatic(IMistType type)
    {
        if(program is null || !SlotRoutes.RoutesAny || SlotSensitivity.MentionsRouted(type))
        {
            return null;
        }

        statics ??= [];
        used = true;
        return $"{TypeNames.Of("MistStamp")}.Static(typeof({TypeNameEmitter.Emit(type)}))";
    }

    public static bool StampsStatics()
    {
        return program is not null && statics is not null && SlotRoutes.RoutesAny;
    }

    /// <summary>
    /// A reference is never filled, one filled value sharing it across every slot; the stampability rule
    /// refuses such storage in a program, so only a hand-built element meets this.
    /// </summary>
    private static bool HoldsReference(IMistType type, int depth)
    {
        return depth < 16 && type switch
        {
            ClassType { IsSupplied: false } or ConstructedType { Definition: ClassType { IsSupplied: false } } or IFunctionType => true,
            ITupleType or StructType or ConstructedType { Definition: StructType }
                => ValueStorage.Describe(type).Fields.Any(field => HoldsReference(field.Type, depth + 1)),
            _ => false,
        };
    }

    public static IEnumerable<IMistType> Registered(object body, IMistType? enclosing)
    {
        if(program is null || Written(program).Count == 0)
        {
            return [];
        }

        var mentioned = StampVisibility.Mentioned(body);
        reach ??= new JointClosings(program);
        placed ??= [.. Written(program).Keys.Where(IsPlaced).Where(Stamps)];
        return placed.Where(type => StampVisibility.Registers(body, mentioned, enclosing, type) || (SpellsMethod(type) && StampVisibility.Places(body, enclosing, type)))
            .Union(WrittenIn(body).Where(type => IsPlaced(type) && StampVisibility.Places(body, enclosing, type) && Stamps(type)), (IEqualityComparer<IMistType>)ReferenceEqualityComparer.Instance)
            .Where(reach.Has);
    }

    private static Dictionary<IMistType, HashSet<TypeParameter>> Written(ProgramModelClass model)
    {
        if(written is null)
        {
            stamps = new WrittenStamps();
            written = new Dictionary<IMistType, HashSet<TypeParameter>>(ReferenceEqualityComparer.Instance);
            var given = StampInstantiations.Edges(model).ToList();

            if(given.Count > 0)
            {
                given.AddRange(model.TypeInterner.ConstructedTypes.SelectMany(stamps.ClosedBy));
                given.AddRange(model.GenericCalls.All().SelectMany(call => call.TypeArguments).SelectMany(stamps.ClosedBy));
            }

            foreach(var (parameter, argument) in given)
            {
                foreach(var type in BodyEmitter.Unaliased(argument) is TypeParameter forwarded ? [forwarded] : stamps.Held(argument))
                {
                    if(!written.TryGetValue(type, out var closes))
                    {
                        closes = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
                        written[type] = closes;
                    }

                    _ = closes.Add(parameter);
                }
            }
        }

        return written;
    }

    private static IReadOnlyList<IMistType> WrittenIn(object body)
    {
        if((bodies ??= new Dictionary<object, IReadOnlyList<IMistType>>(ReferenceEqualityComparer.Instance)).TryGetValue(body, out var known))
        {
            return known;
        }

        var found = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            var given = Closed(node).ToList();
            var closed = given.Select(pair => pair.Argument).Concat(node is Expression expression ? [expression.Type] : []).SelectMany(stamps!.ClosedBy)
                .Select(pair => pair.Argument)
                .Concat(given.Where(pair => pair.Parameter is null || StampInstantiations.IsStamped(pair.Parameter)).Select(pair => pair.Argument));
            found.UnionWith(closed.SelectMany(stamps.Held));
        }

        known = [.. found];
        bodies[body] = known;
        return known;
    }

    private static IEnumerable<(TypeParameter? Parameter, IMistType Argument)> Closed(object node)
    {
        var through = SlotRoutes.ClosedThroughReceiver(node) is var (block, given) ? block.TypeParametersList.Zip(given) : [];

        return node switch
        {
            ArrayCreationExpression creation => [(null, creation.ElementType)],
            StackallocExpression allocation => [(null, allocation.ElementType)],
            InvocationExpression invocation when BodyEmitter.CallTypeArguments(invocation) is var (arguments, parameters, _) => [.. parameters.Zip(arguments), .. through],
            FunctionReferenceExpression reference => [.. reference.Method.TypeParametersList.Zip(reference.TypeArguments), .. through],
            _ => [.. through],
        };
    }

    private static bool IsPlaced(IMistType type)
    {
        return type is not TypeParameter && !IsListed(type);
    }

    private static bool IsListed(IMistType type)
    {
        return StampVisibility.Registrable(type) && TypeParameterReach.Collect(type).Count == 0 && TypeParameterReach.Spelled(type).Count == 0;
    }

    /// <summary>
    /// A closing that carries a value known only at run time shares its holder with every other value, so the
    /// registrar answers for it only where a holder is read for the parameter it closes: the refusal that follows
    /// is then owed. Any other closed type is listed wherever it is written, read or not.
    /// </summary>
    private static IEnumerable<IMistType> Listed(ProgramModelClass model)
    {
        var read = new HashSet<TypeParameter>((open ?? []).OfType<TypeParameter>(), ReferenceEqualityComparer.Instance);
        var forwarded = Written(model).Where(given => given.Key is TypeParameter).ToList();

        for(var grew = true; grew;)
        {
            grew = false;

            foreach(var (argument, closes) in forwarded)
            {
                grew |= closes.Overlaps(read) && read.Add((TypeParameter)argument);
            }
        }

        return Written(model).Where(given => IsListed(given.Key) && Stamps(given.Key) && (!SlotSensitivity.MentionsRouted(given.Key) || given.Value.Overlaps(read)))
            .Select(given => given.Key);
    }

    private static bool SpellsMethod(IMistType type)
    {
        return TypeParameterReach.Spelled(type).Any(parameter => parameter.DeclaringMethod is not null);
    }

    public static IEnumerable<string> Registrations(object body, IMistType? enclosing)
    {
        var registrations = Registered(body, enclosing).Where(type => ReadsWithin(body, type))
            .Select(type => (Type: TypeNameEmitter.Emit(type), Factory: Factory(type, enclosing ?? FieldReceiver.Emitting)))
            .Where(stamp => stamp.Factory is not null)
            .Select(stamp => $"{TypeNames.Of("MistDefault")}<{stamp.Type}>.Ensure({stamp.Factory});")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        used |= registrations.Count > 0;
        return registrations;
    }

    private static bool ReadsWithin(object body, IMistType type)
    {
        var captured = SlotReach.Captured(type).Select(fill => fill.Capture).Where(BodyEmitter.ReadsItsBody).ToList();
        return captured.Count == 0 || captured.All(BodyWalker.DescendantsAndSelf(body).SelectMany(SlotCapture.Of).Contains)
            || !BodyEmitter.OutsideBody(() => Value(type) ?? "").Captures.Any(captured.Contains);
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistDefault<T>");
        using(writer.Block())
        {
            writer.WriteLine($"private static {TypeNames.Of("System.Func")}<T> factory;");
            writer.WriteLine("private static T value;");
            writer.WriteLine("private static bool resolved;");
            writer.WriteBlankLine();
            writer.WriteLine("public static T Value");
            using(writer.Block())
            {
                writer.WriteLine("get");
                using(writer.Block())
                {
                    writer.WriteLine("if(!resolved)");
                    using(writer.Block())
                    {
                        writer.WriteLine($"value = factory is {{ }} create ? create() : {TypeNames.Of("MistStamp")}.Default(typeof(T)) is T stamped ? stamped : default(T);");
                        writer.WriteLine("resolved = true;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("return value;");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static void Ensure({TypeNames.Of("System.Func")}<T> create)");
            using(writer.Block())
            {
                writer.WriteLine("if(factory is null)");
                using(writer.Block())
                {
                    writer.WriteLine("factory = create;");
                    writer.WriteLine("resolved = false;");
                }
            }
        }

        writer.WriteBlankLine();
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistStamp");
        using(writer.Block())
        {
            EmitFill(writer, "T[]", $"{TypeNames.Of("System.Array")}.Fill(storage, value);");
            EmitFill(writer, $"{TypeNames.Of("System.Span")}<T>", "storage.Fill(value);");
            EmitRegistrar(writer);
        }
    }

    private static void EmitFill(CSharpWriter writer, string storage, string fill)
    {
        var name = storage == "T[]" ? "Array" : "Span";

        writer.WriteLine($"public static {storage} {name}<T>({storage} storage)");
        using(writer.Block())
        {
            writer.WriteLine($"return {name}(storage, {TypeNames.Of("MistDefault")}<T>.Value);");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static {storage} {name}<T>({storage} storage, T value)");
        using(writer.Block())
        {
            writer.WriteLine(fill);
            writer.WriteLine("return storage;");
        }

        writer.WriteBlankLine();
    }

    private static void EmitRegistrar(CSharpWriter writer)
    {
        EmitLookup(writer, "Default", program is null || (open is null && witnessed is null) ? [] : Listed(program).OrderBy(TypeNameEmitter.Emit, StringComparer.Ordinal));

        if(StampsStatics())
        {
            writer.WriteBlankLine();
            EmitLookup(writer, "Static", StampInstantiations.Closings(program!, statics!).Where(type => StampVisibility.Registrable(type) && Stamps(type)).Where(HoldsRouted));
        }
    }

    private static void EmitLookup(CSharpWriter writer, string name, IEnumerable<IMistType> registered)
    {
        writer.WriteLine($"public static object {name}({TypeNames.Of("System.Type")} type)");
        using(writer.Block())
        {
            foreach(var type in registered.DistinctBy(TypeNameEmitter.Emit, StringComparer.Ordinal))
            {
                writer.WriteLine($"if(type == typeof({TypeNameEmitter.Emit(type)}))");
                using(writer.Block())
                {
                    writer.WriteLine($"return {(BodyEmitter.Unaliased(type) is ITupleType ? $"({TypeNameEmitter.Emit(type)})" : "")}{RegistryValue(type)};");
                }

                writer.WriteBlankLine();
            }

            writer.WriteLine("return null;");
        }
    }

    private static bool Stamps(IMistType type)
    {
        return !RefStructs.Is(type) && !TypeParameterOccurrences.BearsUnknown(type) && !AnonymousTypeArguments.HasNoName(type)
            && (!DeclaredZero.Holds(type) || (StampRepresentation.AnyManaged && StampRepresentation.Supplies(type)) || HoldsRouted(type))
            && Value(type) is not null;
    }

    private static string? Factory(IMistType type, IMistType? enclosing)
    {
        return SlotReach.Held(type, enclosing, () => Value(type) is { } value ? $"() => {value}" : null);
    }

    private static string? Value(IMistType type)
    {
        return StampRepresentation.Supplies(type) ? StructStamp.WithFactories(type, new DiagnosticBag())
            : Declared(type) ?? StructStamp.OfFields(type) ?? (HoldsRouted(type) ? StructStamp.WithFactories(type, new DiagnosticBag()) : null);
    }

    public static bool ReadsCapture(IMistType type)
    {
        using var unreported = EmissionDiagnostics.Enter(new DiagnosticBag());
        return BodyEmitter.OutsideBody(() => Value(type) ?? "").Captures.Count > 0;
    }

    private static string RegistryValue(IMistType type)
    {
        var (value, captures) = BodyEmitter.OutsideBody(() => Value(type)!);
        var lost = SlotReach.Captured(type).FirstOrDefault(fill => captures.Contains(fill.Capture) && BodyEmitter.ReadsItsBody(fill.Capture));
        if(lost.Capture is null)
        {
            return value;
        }

        using var written = EmissionDiagnostics.Enter(EmissionDiagnostics.Ambient, lost.Capture.Initializer.Node);
        return SlotReach.RefuseCapture(lost.Slot, $"the starting value of '{TypeDisplay.Mist(type)}'");
    }

    internal static string? Declared(IMistType type)
    {
        return BodyEmitter.Unaliased(type) is ITupleType ? StructStamp.WithFactories(type, new DiagnosticBag()) : DefaultSynthesis.Expression(type) ?? StructStamp.DefaultWithParts(type);
    }

    private static bool HoldsRouted(IMistType type)
    {
        using var key = SlotReach.OfKey([]);
        return SlotRoutes.RoutesAny && !SlotSensitivity.MentionsRouted(type)
            && StampRepresentation.Holds(type, held => SlotRoutes.ValueRouted(held).Count > 0, inherited: true);
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose()
        {
            program = null;
            open = null;
            witnessed = null;
            statics = null;
            written = null;
            placed = null;
            stamps = null;
            bodies = null;
            reach = null;
        }
    }
}