using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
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
/// over its own, since flattening leaves it no base to inherit the field from. The field is public
/// because a test or a read reaches it through any receiver, and readonly because an object's type is
/// fixed when it is created. Two overloads coincide when the parameter lists C# sees are the same, spelled
/// here in the order <see cref="MethodEmitter"/> and <see cref="ExtensionBlockEmitter"/> write them: the
/// receiver an extension method takes, the hidden slot parameters, the witnesses and the declared parameters,
/// each as its type alone, under the count of type parameters the method keeps.
/// </summary>
internal static class ValueRouteEmitter
{
    public static bool EmitMembers(MemberType type, CSharpWriter writer, DiagnosticBag diagnostics)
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

            writer.WriteLine(type is AbstractType
                ? $"{SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} {{ get; }}"
                : $"public readonly {SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)};");
            written = true;
        }

        foreach(var (ancestor, _) in type is StructType flattened ? DefaultSynthesis.FlattenedAncestors(flattened) : [])
        {
            var closing = SlotRoutes.ClosingFrom(type, ancestor);

            foreach(var slot in SlotRoutes.ValueRouted(ancestor))
            {
                var argument = closing is not null && slot.Ordinal < closing.TypeArguments.Count ? closing.TypeArguments[slot.Ordinal] : null;
                var value = argument is null ? null : BodyEmitter.SlotValue(argument, diagnostics);

                writer.WriteLine($"public {SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} => "
                    + $"{value ?? EmissionDiagnostics.Fallback("slot value", $"{TypeEmitter.DeclaredName(type)}.{slot.Name}", "default")};");
                written = true;
            }
        }

        written |= EmitReencoding(type, writer, diagnostics);
        written |= AbstractClosingEmitter.EmitAnswers(type, writer, diagnostics);
        written |= AbstractDispatch.EmitDispatchers(type, writer, diagnostics);

        foreach(var closing in Answered(type))
        {
            foreach(var slot in SlotRoutes.Carried(closing.Definition).Except(AbstractClosingEmitter.Slots(closing.Definition)))
            {
                var argument = SlotRoutes.Argument(closing, slot);
                var value = argument is null ? null : slot.IsDependent ? BodyEmitter.SlotValue(argument, diagnostics) : BodyEmitter.Witness(argument, diagnostics);

                writer.WriteLine(
                    $"{(slot.IsDependent || argument is null ? SlotRoutes.Keyword(slot) : ClosingWitnesses.Of(TypeNameEmitter.Emit(argument)))} {TypeNameEmitter.Emit(closing)}.{SlotRoutes.Hidden(slot)} => "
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
        var services = "System.Runtime.CompilerServices";
        var unsafeType = $"{services}.Unsafe";
        var properties = SlotAnchors.NestedProperties(type).ToList();

        writer.WriteLine($"public readonly {target} {SlotAnchors.Reencode}<{parameters}>()");

        foreach(var slot in own)
        {
            writer.WriteLine($"    where {SlotAnchors.TargetParameter(slot)} : {DependentCarrierNames.Witness(slot.Domain!)}");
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

            foreach(var (property, carriers) in properties)
            {
                var reencoded = $"{SlotAnchors.Reencode}<{string.Join(", ", carriers)}>()";

                writer.WriteLine(BackingStorage.DeclaredField(property) is { } field
                    ? $"{unsafeType}.AsRef(in target.{field}) = this.{field}.{reencoded};"
                    : $"{target}.{Backing(property)}(ref target) = {Backing(property)}(ref copy).{reencoded};");
            }

            writer.WriteLine("return target;");
        }

        foreach(var (property, _) in properties.Where(entry => BackingStorage.DeclaredField(entry.Property) is null))
        {
            writer.WriteLine($"[{services}.UnsafeAccessor({services}.UnsafeAccessorKind.Field, Name = \"<{property.Name}>k__BackingField\")]");
            writer.WriteLine($"private static extern ref {TypeNameEmitter.Emit(property.Type)} {Backing(property)}(ref {self} target);");
        }

        var canonical = SlotAnchors.Canonical(type);
        var ownNames = string.Join(", ", own.Select(DependentCarrierNames.Parameter));

        writer.WriteBlankLine();
        writer.WriteLine($"public static implicit operator {canonical}({self} value) => value.{SlotAnchors.Reencode}<{string.Join(", ", own.Select(SlotAnchors.Canonical))}>();");
        writer.WriteLine($"public static implicit operator {self}({canonical} value) => value.{SlotAnchors.Reencode}<{ownNames}>();");

        if(PrintsAsBase(type))
        {
            writer.WriteLine($"public override string ToString() => default({Printed(type)}).ToString();");
            AbstractDispatch.EmitRenamedAnswers(type, writer, diagnostics);
        }

        return true;
    }

    private static bool PrintsAsBase(MemberType type)
    {
        return SlotAnchors.Viewed(type) && !UnionSpecialization.Specializes(type);
    }

    public static bool RenamesToString(Method? method)
    {
        return method is { Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0, DeclaringBlock: null, DeclaringType: MemberType type }
            && PrintsAsBase(type);
    }

    private static string Printed(MemberType type)
    {
        var ordinary = SlotAnchors.Ordinary(type);
        return ordinary.Count == 0 ? TypeEmitter.CleanName(type) : $"{TypeEmitter.CleanName(type)}<{string.Join(", ", ordinary.Select(DependentCarrierNames.Parameter))}>";
    }

    public static void EmitView(MemberType type, string accessibility, CSharpWriter writer)
    {
        if(!SlotAnchors.DeclaresView(type))
        {
            return;
        }

        var own = SlotAnchors.Own(type);

        if(PrintsAsBase(type))
        {
            writer.WriteBlankLine();
            writer.WriteLine($"internal readonly struct {Printed(type)}");
            writer.WriteLine("{");
            writer.WriteLine("}");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"{accessibility}interface {SlotAnchors.ViewDeclared(type)}");
        ConstraintEmitter.Emit(SlotAnchors.Ordinary(type), writer);

        using(writer.Block())
        {
            foreach(var slot in own)
            {
                writer.WriteLine($"{SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)} {{ get; }}");
            }

            writer.WriteLine($"{SlotAnchors.Retargeted(type)} {SlotAnchors.Reencode}<{string.Join(", ", own.Select(SlotAnchors.TargetParameter))}>()");

            for(var i = 0; i < own.Count; i++)
            {
                writer.WriteLine($"    where {SlotAnchors.TargetParameter(own[i])} : {DependentCarrierNames.Witness(own[i].Domain!)}{(i == own.Count - 1 ? ";" : "")}");
            }
        }
    }

    private static string Backing(Property property)
    {
        return $"{SlotAnchors.Stored}Backing{property.Name}";
    }

    private static IEnumerable<ConstructedType> Answered(MemberType type)
    {
        var reached = type is AbstractType abstractType ? abstractType.BaseAbstractTypes : TypeSlots.Reached(type);

        return reached.Select(SlotRoutes.Closing).OfType<ConstructedType>().Where(closing => SlotRoutes.Carried(closing.Definition).Count > 0);
    }

    public static void EmitAssignments(ConcreteType type, CSharpWriter writer)
    {
        foreach(var slot in SlotRoutes.Carried(type))
        {
            writer.WriteLine(SlotRoutes.IsAnchored(slot) && ReferenceEquals(slot.DeclaringType, type)
                ? $"this.{SlotAnchors.Field(slot)} = {SlotAnchors.Encode(slot, SlotRoutes.Hidden(slot), DependentCarrierNames.Parameter(slot))};"
                : $"this.{SlotRoutes.Hidden(slot)} = {SlotRoutes.Hidden(slot)};");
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
        writer.Write($"public {TypeEmitter.CleanName(type)}({string.Join(", ", SlotRoutes.HiddenParameters(SlotRoutes.Carried(type)))})");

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

    public static IReadOnlyList<ConstructorWitness> ClosableConstraints(
        MemberType type, IReadOnlyList<ConstructorWitness> closedConstraints, DiagnosticBag diagnostics)
    {
        if(ClosingWitnesses.Stored(type).Count > 0)
        {
            return [];
        }

        if(closedConstraints.Count == 0 || SlotRoutes.ValueRouted(type) is not [var first, ..] || type.DeclarationNode is not { } node)
        {
            return closedConstraints;
        }

        foreach(var witness in closedConstraints)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.ValueRoutedConstructorConstraintClosure, node, null,
                DiagnosticSnapshot.Type(type, TypeEmitter.DeclaredName(type)), new NameValue(first.Name),
                new SequenceValue(SlotKind.Type, [.. witness.Signature.Select(DiagnosticSnapshot.Type)]));
        }

        return [];
    }

    public static void ReportCoincidingOverloads(IEnumerable<Method> methods, DiagnosticBag diagnostics)
    {
        foreach(var group in methods.Where(method => method.DeclarationNode is not null).GroupBy(method => method.Name, StringComparer.Ordinal))
        {
            var declared = group.ToList();

            if(declared.Count < 2)
            {
                continue;
            }

            var spelled = declared.ConvertAll(Spelled);

            for(var later = 1; later < declared.Count; later++)
            {
                var earlier = spelled.FindIndex(0, later, spelling => spelling == spelled[later]);

                if(earlier < 0 || AbstractDispatch.DistinctName(declared[earlier]) is not null || AbstractDispatch.DistinctName(declared[later]) is not null
                    || ErasedDifference(declared[earlier], declared[later]) is not var (slot, type))
                {
                    continue;
                }

                diagnostics.ReportAtNodeTyped(
                    BackendDiagnostics.CoincidingOverloads, declared[later].DeclarationNode!, null,
                    new NameValue(group.Key), new NameValue(Display(declared[earlier])), new NameValue(slot.Name), type);
            }
        }
    }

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

    private static (TypeParameter Slot, TypeValue Type)? ErasedDifference(Method earlier, Method later)
    {
        for(var i = 0; i < earlier.ParametersList.Count && i < later.ParametersList.Count; i++)
        {
            if(Erased(earlier.ParametersList[i].Type, later.ParametersList[i].Type) is var (slot, type))
            {
                return (slot, DiagnosticSnapshot.Type(type));
            }
        }

        foreach(var method in new[] { later, earlier })
        {
            var own = method.DeclaringBlock is { } block ? [.. block.TypeParametersList, .. method.TypeParametersList] : method.TypeParametersList;

            if(SlotRoutes.ValueRouted(own) is not [var slot, ..])
            {
                continue;
            }

            var carrier = method.ParametersList.Select(parameter => Carrying(parameter.Type, slot)).FirstOrDefault(found => found is not null);

            return (slot, carrier is null
                ? DiagnosticSnapshot.Type(slot, $"{method.Name}<{string.Join(", ", own.Select(parameter => parameter.Name))}>")
                : DiagnosticSnapshot.Type(carrier));
        }

        return null;
    }

    private static (TypeParameter Slot, ConstructedType Type)? Erased(IMistType earlier, IMistType later)
    {
        if(TypeNameEmitter.Closed(earlier) is not ConstructedType first
            || TypeNameEmitter.Closed(later) is not ConstructedType second
            || !ReferenceEquals(first.Definition, second.Definition)
            || first.Definition is not IHasTypeParameters generic)
        {
            return null;
        }

        foreach(var slot in generic.TypeParametersList)
        {
            if(slot.Ordinal >= first.TypeArguments.Count || slot.Ordinal >= second.TypeArguments.Count)
            {
                continue;
            }

            var (one, other) = (first.TypeArguments[slot.Ordinal], second.TypeArguments[slot.Ordinal]);

            if(slot.IsDependent)
            {
                if(!ReferenceEquals(one, other) && (SlotRoutes.IsValueRouted(slot) || LengthErasure.IsLengthIndexed(first)))
                {
                    return (slot, first);
                }
            }
            else if(Erased(one, other) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static ConstructedType? Carrying(IMistType type, TypeParameter slot)
    {
        if(TypeNameEmitter.Closed(type) is not ConstructedType constructed)
        {
            return null;
        }

        foreach(var argument in constructed.TypeArguments)
        {
            if(ReferenceEquals(argument, slot))
            {
                return constructed;
            }

            if(Carrying(argument, slot) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static string Display(Method method)
    {
        var typeParameters = method.TypeParametersList.Count == 0 ? "" : $"<{string.Join(", ", method.TypeParametersList.Select(parameter => parameter.Name))}>";

        return $"{method.Name}{typeParameters}({string.Join(", ", method.ParametersList.Select(parameter => TypeDisplay.Mist(parameter.Type)))})";
    }

    public static void Report(MemberType type, DiagnosticBag diagnostics)
    {
        var node = type.DeclarationNode;

        if(node is null)
        {
            return;
        }

        ReportCoincidingOverloads(type.MethodsList, diagnostics);
    }
}