using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// See <see cref="DefaultSynthesis"/> for which types get these members and why the sentinel exists.
/// </summary>
internal static class DefaultEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        using var witnessing = DefaultWitnesses.Witnessing(type);
        var self = TypeEmitter.EmitOwnName(type);
        var name = TypeEmitter.CleanName(type);
        var sentinel = DefaultSynthesis.UsesSentinel(type);
        var witnesses = DefaultWitnesses.FactoryNames(type);
        // The marker argument is TYPED rather than a bare `default`, which converts to every
        // one-parameter constructor and so leaves the call ambiguous on any type declaring one.
        var marker = $"default({DefaultSynthesis.MarkerType})";
        var routed = SlotRoutes.Carried(type);
        var access = UnwitnessedConstructor.Hidden(type, "public ");
        var hidden = SlotRoutes.HiddenNames(routed).ToList();
        var hiddenParameters = SlotRoutes.HiddenParameters(routed).ToList();
        var baseValues = type is ClassType && type.BaseType is { } baseClosing ? BodyEmitter.BaseSlotValues(baseClosing, diagnostics) : [];
        var chain = DefaultSynthesis.ChainsToBaseSentinel(type)
            ? $" : base({string.Join(", ", baseValues.Concat(DefaultSynthesis.BaseWitnesses(type).Prepend(sentinel ? "marker" : marker)))})"
            : baseValues.Count > 0 ? $" : base({string.Join(", ", baseValues)})" : "";

        if(sentinel && !DefaultSynthesis.NeedsSentinel(type))
        {
            SeparateMember(writer, ref anyEmitted);
            UnwitnessedConstructor.Emit(type, "public ", name, [], [], writer, diagnostics);
            writer.WriteLine($"{access}{name}({string.Join(", ", hiddenParameters)}) : this({string.Join(", ", hidden.Concat(DefaultWitnesses.CompatibilityArguments(type, factory: true).Prepend(marker)))})");
            using(writer.Block())
            {
            }

            SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"{access}{name}({string.Join(", ", hiddenParameters.Concat(DefaultWitnesses.FactoryParameters(type)))}) : this({string.Join(", ", hidden.Concat(witnesses.Prepend(marker)))})");
            using(writer.Block())
            {
            }
        }

        SeparateMember(writer, ref anyEmitted);
        if(!sentinel)
        {
            UnwitnessedConstructor.Emit(type, "public ", name, [], [], writer, diagnostics);
        }

        var tracks = ConstructionLowering.TracksStructFields(type);
        var runtime = tracks ? ConstructionLowering.Runtime() : null;
        var call = ConstructionLowering.CallParameter;
        var constructorParameters = hiddenParameters.Concat(sentinel
            ? DefaultWitnesses.FactoryParameters(type).Prepend($"{DefaultSynthesis.MarkerType} marker") : []).ToArray();
        var factoryParameters = hiddenParameters.Concat(DefaultWitnesses.FactoryParameters(type)).ToArray();
        var arguments = hidden.Concat(sentinel ? witnesses.Prepend(marker) : []).ToArray();
        var visibility = sentinel ? DefaultSynthesis.SentinelAccessibility(type) : access.TrimEnd();
        if(runtime is not null)
        {
            var forwarded = hidden.Concat(sentinel ? witnesses.Prepend("marker") : []).Prepend($"default({runtime}.Call)");
            writer.WriteLine($"{visibility} {name}({string.Join(", ", constructorParameters)}) : this({string.Join(", ", forwarded)})");
            using(writer.Block())
            {
            }

            writer.WriteBlankLine();
            writer.WriteLine($"internal {name}({string.Join(", ", constructorParameters.Prepend($"{runtime}.Call {call}"))}){chain}");
        }
        else
        {
            writer.WriteLine($"{visibility} {name}({string.Join(", ", constructorParameters)}){chain}");
        }

        using(writer.Block())
        {
            ValueRouteEmitter.EmitAssignments(type, writer);
            DefaultWitnesses.EmitAssignments(type, writer);
            if(runtime is not null)
            {
                BodyEmitter.EmitConstructionReceiver(type, call, $"{runtime}.State.NewValue()",
                    initializeFields: !StructFieldInitializers.Deferred(type), writer, emitBody);
            }
            else
            {
                emitBody(null);
            }
        }

        SeparateMember(writer, ref anyEmitted);
        var hiding = HidesInheritedFactory(type) ? "new " : "";
        writer.WriteLine($"public {hiding}static {self} {DefaultSynthesis.FactoryName}({string.Join(", ", factoryParameters)})");
        using(writer.Block())
        {
            writer.WriteLine($"return new {self}({string.Join(", ", arguments)});");
        }

        if(runtime is not null)
        {
            writer.WriteBlankLine();
            writer.WriteLine($"internal static {self} {DefaultSynthesis.FactoryName}({string.Join(", ", factoryParameters.Prepend($"{runtime}.Call {call}"))})");
            using(writer.Block())
            {
                writer.WriteLine($"return new {self}({string.Join(", ", arguments.Prepend(call))});");
            }
        }

        void emitBody(string? state)
        {
            StructFieldInitializers.Emit(type, state, writer, diagnostics);
            EmitAssignments(type, DefaultSynthesis.FlattenedAssignments(type), writer, diagnostics, state);
        }
    }

    private static bool HidesInheritedFactory(ConcreteType type)
    {
        if(type is not ClassType)
        {
            return false;
        }

        var signature = FactorySignature(type).ToList();
        var path = new List<ConstructedType>();
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var written = type.BaseType;
            written is not null && Defaultability.DeclarationOf(written) is ClassType { Assembly.Kind: not MistAssemblyKind.Ambient } ancestor;
            written = ancestor.BaseType)
        {
            if(!seen.Add(ancestor))
            {
                break;
            }

            if(written is ConstructedType construction)
            {
                path.Add(construction);
            }

            using var through = TypeEmitter.Substituting(path);
            if(DefaultSynthesis.IsDefaultable(ancestor)
                && signature.SequenceEqual(FactorySignature(ancestor)))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> FactorySignature(ConcreteType type)
    {
        return DefaultWitnesses.Of(type).Select(parameter => $"{TypeNames.Of("System.Func")}<{TypeNameEmitter.Emit(parameter)}>")
            .Concat(ConstructorWitnesses.Parameters(ConstructorWitnesses.Stored(type)).Select(parameter => parameter[..parameter.LastIndexOf(' ')]));
    }

    public static void EmitImplicitConstruction(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var name = TypeEmitter.CleanName(type);
        var routed = SlotRoutes.Carried(type);
        var access = UnwitnessedConstructor.Hidden(type, "public ");
        var parameters = SlotRoutes.HiddenParameters(routed).Concat(DefaultWitnesses.FactoryParameters(type)).ToList();
        SeparateMember(writer, ref anyEmitted);
        UnwitnessedConstructor.Emit(type, "public ", name, [], [], writer, diagnostics);
        writer.WriteLine($"{access}{name}({string.Join(", ", SlotRoutes.HiddenParameters(routed))}) : this({string.Join(", ", SlotRoutes.HiddenNames(routed).Concat(DefaultWitnesses.CompatibilityArguments(type, factory: true)))})");
        using(writer.Block())
        {
        }

        SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"{access}{name}({string.Join(", ", parameters)})");
        using(writer.Block())
        {
            ValueRouteEmitter.EmitAssignments(type, writer);
            DefaultWitnesses.EmitAssignments(type, writer);
            using var witnessing = DefaultWitnesses.Witnessing(type);
            EmitAssignments(type, DefaultSynthesis.FlattenedAssignments(type), writer, diagnostics);
        }
    }

    private static void EmitAssignments(ConcreteType type, List<DefaultAssignment> assignments, CSharpWriter writer, DiagnosticBag diagnostics, string? receiverState = null)
    {
        using var within = BodyEmitter.Within(type);

        foreach(var assignment in assignments)
        {
            var (slot, value, binding) = assignment;
            using var through = TypeEmitter.Substituting(assignment.Path);
            using var reached = UnsafeReach.Within(DefaultWitnesses.Declaring(slot), value);

            if(binding is not null)
            {
                EmitBinding(slot, binding, writer, diagnostics);
                continue;
            }

            // FieldEmitter and PropertyEmitter write the initializer onto the declaration, and C# runs
            // initializers in every constructor that does not chain to another -- this one included -- so
            // the slot already holds it here, and assigning it again would run the initializer twice.
            if(value is not null && ReferenceEquals(value, slot.Initializer) && !DefaultWitnesses.Deferred(value, DefaultWitnesses.Declaring(slot)))
            {
                continue;
            }

            if(value is not null)
            {
                ShiftedPackElements.RefuseInitializer(value, slot.Type, diagnostics);
                var state = receiverState is not null && StructFieldInitializers.StateKey(slot) is { } key
                    ? $"{ConstructionLowering.Runtime()}.State.Field(ref {receiverState}, {key})"
                    : ConstructionLowering.InstanceInitializerState(slot);
                EmitValue(value, $"this.{BackingStorage.Slot(slot)}", writer, diagnostics, state is null ? null : slot.Type, state);
                continue;
            }

            if(PackedStorage.Region(slot.Member) is not null && (!DeclaredZero.DeclaresWithin(slot.Type) || !Defaultability.HasZero(TypeNameEmitter.Closed(slot.Type))))
            {
                continue;
            }

            var zero = DefaultSynthesis.StorageZero(slot.Type) ?? StorageStamping.Declared(slot.Type);
            if(zero is null)
            {
                EmissionDiagnostics.Report(diagnostics, "storage default", TypeDisplay.Mist(slot.Type), slot.DeclarationNode);
                zero = "default";
            }

            writer.WriteLine($"this.{BackingStorage.Slot(slot)} = {zero};");
        }
    }

    /// <summary>
    /// A field bound to a concrete type: that type's own default, then the nested overrides, then the
    /// assignment. Built through a LOCAL rather than assigned and then overridden through the field,
    /// because the field's declared type is the abstract one the binding exists to widen from, and its
    /// members would not be reachable through it.
    /// </summary>
    private static void EmitBinding(
        InstanceStorage field, DefaultBindingEntry binding, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var local = $"__default_{field.Name}";

        writer.WriteLine(
            $"var {local} = {DefaultSynthesis.Expression(binding.BoundType!)};");

        foreach(var nested in binding.NestedEntries.OfType<DefaultValueEntry>())
        {
            EmitValue(nested.Value, $"{local}.{IdentifierSpelling.Of(nested.FieldName)}", writer, diagnostics);
        }

        writer.WriteLine($"this.{BackingStorage.Slot(field)} = {local};");
    }

    private static void EmitValue(
        Expression value, string target, CSharpWriter writer, DiagnosticBag diagnostics, IMistType? slot = null, string? construction = null)
    {
        StatementHost.EmitInPlace(value, writer, diagnostics,
            () => BodyEmitter.EmitSequenced(value, $"{target} = ", writer, diagnostics, slot: slot, construction: construction));
    }

    private static void SeparateMember(CSharpWriter writer, ref bool anyEmitted)
    {
        if(anyEmitted)
        {
            writer.WriteBlankLine();
        }

        anyEmitted = true;
    }
}