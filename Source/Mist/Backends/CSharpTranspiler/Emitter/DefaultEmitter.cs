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
/// Emits the members <c>default(T)</c> resolves through: an initializer holding each field's default,
/// and a factory returning an instance built from it. See <see cref="DefaultSynthesis"/> for which
/// types get them and why the sentinel exists.
/// </summary>
internal static class DefaultEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        using var witnessing = DefaultWitnesses.Witnessing(type);
        var self = TypeEmitter.EmitTypeName(type);
        var name = TypeEmitter.CleanName(type);
        var sentinel = DefaultSynthesis.UsesSentinel(type);
        var witnesses = DefaultWitnesses.FactoryNames(type);
        // The marker argument is TYPED rather than a bare `default`, which converts to every
        // one-parameter constructor and so leaves the call ambiguous on any type declaring one.
        var marker = $"default({DefaultSynthesis.MarkerType})";
        var routed = SlotRoutes.Carried(type);
        var hidden = SlotRoutes.HiddenNames(routed).ToList();
        var hiddenParameters = SlotRoutes.HiddenParameters(routed).ToList();
        var baseValues = type is ClassType && type.BaseType is { } baseClosing ? BodyEmitter.SlotValues(baseClosing, diagnostics) : [];
        var chain = DefaultSynthesis.ChainsToBaseSentinel(type)
            ? $" : base({string.Join(", ", baseValues.Concat(DefaultSynthesis.BaseWitnesses(type).Prepend(sentinel ? "marker" : marker)))})"
            : baseValues.Count > 0 ? $" : base({string.Join(", ", baseValues)})" : "";

        if(sentinel && !DefaultSynthesis.NeedsSentinel(type))
        {
            SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"public {name}({string.Join(", ", hiddenParameters)}) : this({string.Join(", ", hidden.Concat(DefaultWitnesses.CompatibilityArguments(type, factory: true).Prepend(marker)))})");
            using(writer.Block())
            {
            }

            SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"public {name}({string.Join(", ", hiddenParameters.Concat(DefaultWitnesses.FactoryParameters(type)))}) : this({string.Join(", ", hidden.Concat(witnesses.Prepend(marker)))})");
            using(writer.Block())
            {
            }
        }

        SeparateMember(writer, ref anyEmitted);

        if(sentinel)
        {
            var parameters = hiddenParameters.Concat(DefaultWitnesses.FactoryParameters(type).Prepend($"{DefaultSynthesis.MarkerType} marker"));
            writer.WriteLine($"{DefaultSynthesis.SentinelAccessibility(type)} {name}({string.Join(", ", parameters)}){chain}");
        }
        else
        {
            writer.WriteLine($"public {name}({string.Join(", ", hiddenParameters)}){chain}");
        }

        using(writer.Block())
        {
            ValueRouteEmitter.EmitAssignments(type, writer);
            DefaultWitnesses.EmitAssignments(type, writer);
            EmitAssignments(type, DefaultSynthesis.FlattenedAssignments(type), writer, diagnostics);
        }

        SeparateMember(writer, ref anyEmitted);
        var hiding = HidesInheritedFactory(type) ? "new " : "";
        writer.WriteLine($"public {hiding}static {self} {DefaultSynthesis.FactoryName}({string.Join(", ", hiddenParameters.Concat(DefaultWitnesses.FactoryParameters(type)))})");
        using(writer.Block())
        {
            var arguments = string.Join(", ", hidden.Concat(sentinel ? witnesses.Prepend(marker) : []));
            writer.WriteLine($"return new {self}({arguments});");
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
        var parameters = SlotRoutes.HiddenParameters(routed).Concat(DefaultWitnesses.FactoryParameters(type)).ToList();
        SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"public {name}({string.Join(", ", SlotRoutes.HiddenParameters(routed))}) : this({string.Join(", ", SlotRoutes.HiddenNames(routed).Concat(DefaultWitnesses.CompatibilityArguments(type, factory: true)))})");
        using(writer.Block())
        {
        }

        SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"public {name}({string.Join(", ", parameters)})");
        using(writer.Block())
        {
            ValueRouteEmitter.EmitAssignments(type, writer);
            DefaultWitnesses.EmitAssignments(type, writer);
            using var witnessing = DefaultWitnesses.Witnessing(type);
            EmitAssignments(type, DefaultSynthesis.FlattenedAssignments(type), writer, diagnostics);
        }
    }

    private static void EmitAssignments(ConcreteType type, List<DefaultAssignment> assignments, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var within = BodyEmitter.Within(type);

        foreach(var assignment in assignments)
        {
            var (slot, value, binding) = assignment;
            using var through = TypeEmitter.Substituting(assignment.Path);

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
                EmitValue(value, $"this.{BackingStorage.Slot(slot)}", writer, diagnostics);
                continue;
            }

            writer.WriteLine($"this.{BackingStorage.Slot(slot)} = {DefaultSynthesis.StorageZero(slot.Type)!};");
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

    private static void EmitValue(Expression value, string target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var lifetimes = LifetimeLowering.EnterSwitchFields([value]);
        BodyEmitter.EmitSequenced(value, $"{target} = ", writer, diagnostics);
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