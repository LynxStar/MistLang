using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Bare storage holds its element type's declared default, which C# zero-fills. An element is filled with its
/// default at the allocation where the body can write it, which a struct that only mentions a type parameter
/// allows; one that holds a type parameter reads <c>MistDefault</c>, a static holder per closed type, rather than a
/// witness, because a stored witness would make a stampable struct managed and unfit for <c>stackalloc</c>. The
/// holder answers from registrations of the closed instantiations the whole program reaches
/// (<see cref="StampInstantiations"/>), made where <see cref="StampVisibility"/> can name them, and from the CLR
/// zero for the rest. A struct holding a value-routed one is registered though it declares no default, since the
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
    private static IReadOnlyList<IMistType>? hidden;

    [ThreadStatic]
    private static JointClosings? reach;

    public static IDisposable Enter(ProgramModelClass model)
    {
        program = model;
        open = null;
        witnessed = null;
        statics = null;
        used = false;
        hidden = null;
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
            ClassType { IsIntrinsic: false } or ConstructedType { Definition: ClassType { IsIntrinsic: false } } or IFunctionType => true,
            ITupleType or StructType or ConstructedType { Definition: StructType }
                => ValueStorage.Describe(type).Fields.Any(field => HoldsReference(field.Type, depth + 1)),
            _ => false,
        };
    }

    public static IEnumerable<IMistType> Registered(object body, IMistType? enclosing)
    {
        if(program is null || (hidden ??= Stamped(StampInstantiations.Candidates(program), nameable: false)).Count == 0)
        {
            return [];
        }

        var mentioned = StampVisibility.Mentioned(body);
        reach ??= new JointClosings(program);
        return hidden.Where(type => StampVisibility.Registers(body, mentioned, enclosing, type) && reach.Has(type));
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
        EmitLookup(writer, "Default", program is null ? [] : Stamped(StampInstantiations.Close(program, open ?? []), nameable: true)
            .Concat(Stamped(StampInstantiations.Close(program, witnessed ?? []), nameable: true)
                .Where(type => !SlotSensitivity.MentionsRouted(type))));

        if(StampsStatics())
        {
            writer.WriteBlankLine();
            EmitLookup(writer, "Static", Stamped(StampInstantiations.Closings(program!, statics!), nameable: true).Where(HoldsRouted));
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

    private static List<IMistType> Stamped(IReadOnlyList<IMistType> instances, bool nameable)
    {
        return [.. instances.Where(type => !RefStructs.Is(type) && StampVisibility.Registrable(type) == nameable && !TypeParameterOccurrences.BearsUnknown(type)
            && (!DeclaredZero.Holds(type) || (StampRepresentation.AnyManaged && StampRepresentation.Supplies(type)) || HoldsRouted(type))
            && Value(type) is not null)];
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
            hidden = null;
            reach = null;
        }
    }
}