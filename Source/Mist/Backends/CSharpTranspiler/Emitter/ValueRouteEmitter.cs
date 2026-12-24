using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The members a value-routed declaration carries its slot values in: a class or struct keeps each in
/// a public readonly field set by every constructor, and an abstract's dependent slot is found again through
/// the members <see cref="AbstractClosingEmitter"/> declares and answers, while a witness it carries is a getter
/// an implementing type answers for each abstract it names explicitly, so a type implementing two abstracts whose slots
/// share a name answers each on its own. A struct answers each absorbed ancestor's slot as a property
/// over its own, since flattening leaves it no base to inherit the field from; <see cref="InheritedSlots"/> names
/// them. The field is public
/// because a test or a read reaches it through any receiver, and readonly because an object's type is
/// fixed when it is created. A witness taken only on account of array lengths is private behind an internal getter, so
/// that no serializer finds it. The getter answers the shared witness for a null field, which CLR code leaves when it skips the
/// constructor and a constructor stores for a closing without lengths, so that C# finds the two structs equal. A struct
/// keeps every other witness in a holder, whose getter answers a missing one only where <see cref="ClosingWitnesses"/>
/// lets a zeroed struct be asked. Its constructor stores the witness as it came, because one equal to the shared witness
/// may still carry a stamp the shared one lacks, and the holder compares what the getter answers, so that C# finds a
/// zeroed struct and a constructed one equal.
/// </summary>
internal static class ValueRouteEmitter
{
    public static bool EmitMembers(MemberType type, IReadOnlyList<InheritedSlot> inherited,
        HashSet<(Method Slot, string Signature)> explicitDispatchers, CSharpWriter writer, DiagnosticBag diagnostics, VariadicUseRegistry? uses = null)
    {
        var written = false;

        written |= AbstractClosingEmitter.EmitDeclarations(type, writer);

        foreach(var slot in SlotRoutes.Carried(type).Except(AbstractClosingEmitter.Slots(type)))
        {
            if(SlotRoutes.IsAnchored(slot) && ReferenceEquals(slot.DeclaringType, type))
            {
                writer.WriteLine($"public readonly {SlotRoutes.Keyword(slot)} {SlotAnchors.Field(slot)};");
                writer.WriteLine($"public readonly {SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} => {SlotAnchors.Decode(slot, SlotAnchors.Field(slot))};");
                written = true;
                continue;
            }

            if(ClosingWitnesses.Unwitnessed(slot, type) is { } shared)
            {
                writer.WriteLine($"[{TypeNames.Attribute("System.NonSerialized")}]");

                if(shared == "Zeroed")
                {
                    writer.WriteLine($"private readonly {ClosingWitnesses.Held(slot)} {ClosingWitnesses.Field(slot)};");
                    writer.WriteLine($"internal readonly {SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} => {ClosingWitnesses.Field(slot)}.Read;");
                    written = true;
                    continue;
                }

                writer.WriteLine($"private readonly {SlotRoutes.Keyword(slot)} {ClosingWitnesses.Field(slot)};");
                writer.WriteLine($"internal {(type is StructType ? "readonly " : "")}{SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} => {ClosingWitnesses.Field(slot)} ?? {SlotRoutes.Keyword(slot)}.{shared};");
                written = true;
                continue;
            }

            writer.WriteLine(type is AbstractType
                ? $"{(ClosingWitnesses.IsPlain(slot) ? "internal " : "")}{SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} {{ get; }}"
                : $"public readonly {SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)};");
            written = true;
        }

        foreach(var slot in inherited.Where(slot => slot.Written))
        {
            writer.WriteLine(slot.Slot.IsDependent
                ? $"public {SlotRoutes.Keyword(slot.Slot)} {slot.Name} => {slot.Value};"
                : $"internal readonly {ClosingWitnesses.Of(TypeNameEmitter.Emit(slot.Witnessed!))} {slot.Name} => {slot.Value};");
            written = true;
        }

        foreach(var slot in SlotAnchors.DeclaresView(type) ? SlotAnchors.Enclosing(type) : [])
        {
            writer.WriteLine($"readonly {SlotRoutes.Keyword(slot)} {SlotAnchors.ViewDeclared(type)}.{SlotRoutes.Hidden(slot)} => {SlotRoutes.Hidden(slot)};");
        }

        written |= EmitReencoding(type, writer, diagnostics);
        written |= AbstractClosingEmitter.EmitAnswers(type, writer, diagnostics);
        written |= AbstractDispatch.EmitDispatchers(type, explicitDispatchers, writer, diagnostics, uses);

        foreach(var closing in Answered(type))
        {
            foreach(var slot in SlotRoutes.Carried(closing.Definition).Except(AbstractClosingEmitter.Slots(closing.Definition)))
            {
                var argument = SlotRoutes.Argument(closing, slot);
                var value = argument is null ? null : slot.IsDependent ? BodyEmitter.SlotValue(argument, diagnostics) : BodyEmitter.Witness(argument, diagnostics, slot: slot, nominal: argument);

                writer.WriteLine(
                    $"{(slot.IsDependent || argument is null ? SlotRoutes.Keyword(slot) : ClosingWitnesses.Of(TypeNameEmitter.EmitNominal(argument)))} {TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing)}.{SlotRoutes.Hidden(slot)} => "
                    + $"{value ?? EmissionDiagnostics.Fallback("slot value", $"{TypeDisplay.Mist(closing)}.{slot.Name}", "default")};");
                written = true;
            }
        }

        return written;
    }

    private static bool EmitReencoding(MemberType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var own = SlotAnchors.Own(type);

        if(own.Count == 0)
        {
            return false;
        }

        var self = TypeEmitter.EmitTypeName(type);
        var target = SlotAnchors.Retargeted(type);
        var parameters = string.Join(", ", own.Select(SlotAnchors.TargetParameter));
        var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        var properties = SlotAnchors.NestedProperties(type, diagnostics).ToList();

        writer.WriteLine($"public readonly {target} {SlotAnchors.Reencode}<{parameters}>()");

        foreach(var slot in own)
        {
            writer.WriteLine($"    where {SlotAnchors.TargetParameter(slot)} : {TypeNames.Of("", DependentCarrierNames.Witness(slot.Domain!)!)}");
        }

        using(writer.Block())
        {
            writer.WriteLine("var copy = this;");
            writer.WriteLine($"ref var target = ref {unsafeType}.As<{self}, {target}>(ref copy);");

            foreach(var slot in own)
            {
                writer.WriteLine($"{unsafeType}.AsRef(in target.{SlotAnchors.Field(slot)}) = {SlotAnchors.Encode(slot, $"this.{SlotRoutes.Hidden(slot)}", SlotAnchors.TargetParameter(slot))};");
            }

            foreach(var (field, carriers) in SlotAnchors.NestedFields(type, diagnostics))
            {
                writer.WriteLine($"{unsafeType}.AsRef(in target.{field}) = this.{field}.{SlotAnchors.Reencode}<{string.Join(", ", carriers)}>();");
            }

            foreach(var (property, _, carriers) in properties)
            {
                var reencoded = $"{SlotAnchors.Reencode}<{string.Join(", ", carriers)}>()";

                writer.WriteLine(BackingStorage.DeclaredField(property) is { } field
                    ? $"{unsafeType}.AsRef(in target.{field}) = this.{field}.{reencoded};"
                    : $"{target}.{Backing(property)}(ref target) = {Backing(property)}(ref copy).{reencoded};");
            }

            writer.WriteLine("return target;");
        }

        foreach(var (property, stored, _) in properties.Where(entry => BackingStorage.DeclaredField(entry.Property) is null))
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}({TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}.Field, Name = \"{BackingStorage.MetadataName(property)}\")]");
            writer.WriteLine($"private static extern ref {TypeNameEmitter.Emit(stored)} {Backing(property)}(ref {self} target);");
        }

        var canonical = SlotAnchors.Canonical(type);
        var ownNames = string.Join(", ", own.Select(DependentCarrierNames.Parameter));

        writer.WriteBlankLine();
        writer.WriteLine($"public static implicit operator {canonical}({self} value) => value.{SlotAnchors.Reencode}<{string.Join(", ", own.Select(SlotAnchors.Canonical))}>();");
        writer.WriteLine($"public static implicit operator {self}({canonical} value) => value.{SlotAnchors.Reencode}<{ownNames}>();");

        if(PrintsAsBase(type))
        {
            writer.WriteLine($"public override string ToString() => {Printed(type)};");
            AbstractDispatch.EmitRenamedAnswers(type, writer, diagnostics);
        }

        return true;
    }

    private static bool PrintsAsBase(MemberType type)
    {
        return type.DeclaringType is null && SlotAnchors.Viewed(type) && !UnionSpecialization.Specializes(type);
    }

    public static bool RenamesToString(Method? method)
    {
        return method is { Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0, DeclaringBlock: null, DeclaringType: MemberType type }
            && PrintsAsBase(type);
    }

    private static string Printed(MemberType type)
    {
        var ordinary = SlotAnchors.Ordinary(type);
        var name = $"{(type.NamespaceName.Length == 0 ? "" : $"{IdentifierSpelling.Namespace(type.NamespaceName)}.")}{TypeEmitter.DeclaredName(type)}";
        return ordinary.Count == 0 ? $"\"{name}\"" : $"$\"{name}`{ordinary.Count}[{string.Join(",", ordinary.Select(parameter => $"{{typeof({DependentCarrierNames.Parameter(parameter)})}}"))}]\"";
    }

    public static void EmitView(MemberType type, string accessibility, CSharpWriter writer)
    {
        if(!SlotAnchors.DeclaresView(type))
        {
            return;
        }

        var own = SlotAnchors.Own(type);

        writer.WriteBlankLine();
        writer.WriteLine($"{accessibility}interface {SlotAnchors.ViewDeclared(type)}");
        ConstraintEmitter.Emit(SlotAnchors.Ordinary(type), writer);

        using(writer.Block())
        {
            foreach(var slot in SlotAnchors.Enclosing(type).Concat(own))
            {
                writer.WriteLine($"{SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} {{ get; }}");
            }

            writer.WriteLine($"{SlotAnchors.Retargeted(type)} {SlotAnchors.Reencode}<{string.Join(", ", own.Select(SlotAnchors.TargetParameter))}>()");

            for(var i = 0; i < own.Count; i++)
            {
                writer.WriteLine($"    where {SlotAnchors.TargetParameter(own[i])} : {TypeNames.Of("", DependentCarrierNames.Witness(own[i].Domain!)!)}{(i == own.Count - 1 ? ";" : "")}");
            }
        }
    }

    private static string Backing(Property property)
    {
        return $"{SlotAnchors.Stored}Backing{BackingStorage.MemberName(property)}";
    }

    private static IEnumerable<ConstructedType> Answered(MemberType type)
    {
        var reached = type is AbstractType abstractType ? abstractType.BaseAbstractTypes : SlotLift.Reached(type);

        return reached.Select(SlotRoutes.Closing).OfType<ConstructedType>().Where(closing => SlotRoutes.Carried(closing.Definition).Count > 0);
    }

    public static void EmitAssignments(ConcreteType type, CSharpWriter writer)
    {
        foreach(var slot in SlotRoutes.Carried(type))
        {
            var hidden = SlotRoutes.Hidden(slot);
            writer.WriteLine(SlotRoutes.IsAnchored(slot) && ReferenceEquals(slot.DeclaringType, type)
                ? $"this.{SlotAnchors.Field(slot)} = {SlotAnchors.Encode(slot, hidden, DependentCarrierNames.Parameter(slot))};"
                : ClosingWitnesses.Unwitnessed(slot, type) switch
                {
                    "Plain" => $"this.{ClosingWitnesses.Field(slot)} = {SlotRoutes.Keyword(slot)}.Plain.Equals({hidden}) ? null : {hidden};",
                    { } => $"this.{ClosingWitnesses.Field(slot)} = new {ClosingWitnesses.Held(slot)}({hidden});",
                    null => $"this.{hidden} = {hidden};",
                });
        }

        StaticHolderEmitter.Touch(type, writer);
    }

    public static bool NeedsConstructor(ConcreteType type)
    {
        return SlotRoutes.Carried(type).Count > 0
            && !type.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic)
            && !DefaultSynthesis.IsDefaultable(type)
            && (DefaultSynthesis.NeedsSentinel(type) || DefaultWitnesses.FactoryParameters(type).Count == 0);
    }

    public static void EmitConstructor(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        UnwitnessedConstructor.Emit(type, "public ", TypeEmitter.CleanName(type), [], [], writer, diagnostics);
        writer.Write($"{UnwitnessedConstructor.Hidden(type, "public ")}{TypeEmitter.CleanName(type)}({string.Join(", ", SlotRoutes.HiddenParameters(SlotRoutes.Carried(type)))})");

        if(type is ClassType && type.BaseType is { } baseType)
        {
            ConstructorEmitter.EmitImplicitChain(type, baseType, writer, diagnostics);
        }

        writer.AppendLine();
        using(writer.Block())
        {
            EmitAssignments(type, writer);
            DefaultWitnesses.EmitInitializers(type, writer, diagnostics);
        }
    }

    /// <summary>
    /// Two overloads coincide when the parameter lists C# sees are the same, so this follows the order
    /// <see cref="MethodEmitter"/> and <see cref="ExtensionBlockEmitter"/> write them in.
    /// </summary>
    internal static string Spelled(Method method)
    {
        var block = method.DeclaringBlock;
        var declared = method.TypeParametersList;
        var carried = block is null ? declared : [.. block.TypeParametersList, .. declared];
        var parts = new List<string>();

        if(block is { ResolvedReceiverType: { } receiver } && !method.Modifiers.IsStatic)
        {
            parts.Add(TypeNameEmitter.Emit(receiver));
        }

        parts.AddRange(SlotRoutes.Carried(method is { Modifiers.IsStatic: true, DeclaringType: MemberType declaring } ? declaring : null).Select(SlotRoutes.Keyword));
        parts.AddRange(SlotRoutes.Carried(carried).Select(SlotRoutes.Keyword));
        parts.AddRange(DefaultWitnesses.StaticParameters(method).Select(DefaultConstraintWitness.Parameter));
        parts.AddRange(DefaultConstraintWitness.Parameters(declared));
        parts.AddRange(method is { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner } ? ConstructorWitnesses.Parameters(ConstructorWitnesses.Stored(owner)) : []);
        parts.AddRange(ConstructorWitnesses.Parameters(ConstructorWitnesses.Of(declared)));
        parts.AddRange(ContextKeyWitnesses.Parameters(method));
        parts.AddRange(method.ParametersList.Select(parameter =>
            RefKeywords.For(parameter.Modifier.IsRef, parameter.Modifier.IsReadonly) + ParameterEmitter.SpelledType(parameter, NativeSlotNullability.Declares(parameter))));

        return $"{carried.Count(parameter => !SlotRoutes.IsValueRouted(parameter))}:{string.Join(",", parts)}";
    }
}