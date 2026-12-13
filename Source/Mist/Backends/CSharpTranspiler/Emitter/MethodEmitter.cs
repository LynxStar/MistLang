using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class MethodEmitter
{
    public static void Emit(
        Method method,
        bool emitReadonly,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        MemberType? owner = null)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, method.DeclarationNode);
        if(IntrinsicCloneEmitter.Forwards(method.Modifiers, method.DeclaringType))
        {
            IntrinsicCloneEmitter.EmitMethod(method, writer, diagnostics);
            return;
        }

        var fills = NativeSlotFills.Fills(method);
        var drop = OwnDrop(method, owner);
        var self = owner ?? method.DeclaringType;
        if(AsyncStructReceiver.DeclarationRefusal(method, self) is { } reason)
        {
            AsyncLentLocations.Refuse(method, method.DeclarationNode ?? method.Body!.Node, reason, diagnostics);
            return;
        }

        var receiver = AsyncStructReceiver.NeedsCell(method) ? RespelledGroups.OpenOwner(self!) : null;
        if(receiver is not null && self is StructType structure && AsyncPromotion.Interner is { } interner
            && ContextCalls.Answers(structure, interner).Any(answer => ReferenceEquals(answer.Answer.Member, method)))
        {
            EmitSlotReceiver(method, receiver, writer, diagnostics);
        }

        var closing = method.ImplementedClosing;
        var hidden = closing is null ? null : QualifiedCall.HiddenName(method);
        var declared = StaticCopyReach.Modifiers(method, owner);
        if(closing is not null)
        {
            declared = declared with { Accessibility = Accessibility.Public };
        }

        var modifiers = MemberModifierEmitter.Emit(receiver is not null ? declared with { IsStatic = true } : declared, receiver is null && emitReadonly, fills)
            + (!fills && closing is null && HidesObjectToString(method) && !ValueRouteEmitter.RenamesToString(method) ? "new " : "")
            + (drop is not null && closing is null ? DropInsertion.DropModifier(drop) : "")
            + (AsyncPromotion.EmitsAsync(method) ? "async " : "");

        AttributeEmitter.EmitLines(method.DeclaredAttributesList, writer, diagnostics);
        var absorbing = StaticHolders.AbsorbingHolder(method, owner);
        writer.WriteLine($"{modifiers}{EmitSignature(method, diagnostics, hidden, absorbing: absorbing, receiver: receiver)}");
        ConstraintEmitter.Emit(Kept(method), writer, liftSlots: true, overriding: fills);
        using var carried = receiver is not null ? ReceiverSpelling.Enter(receiver, qualifiesEveryMember: true, hasCell: true) : null;
        using(writer.Block())
        {
            using var copied = owner is not null && method.Modifiers.IsStatic ? BodyEmitter.CopyingStatics(owner, method.DeclaringType) : null;
            StaticHolderEmitter.Touch(StaticHolders.MethodEntryHolder(method, owner, absorbing), writer, absorbing);

            if(method.Body is not null && drop is not null && DropInsertion.ChainsBaseDrop(method))
            {
                writer.WriteLine("try");
                using(writer.Block())
                {
                    BodyEmitter.EmitMethodBody(method, method.Body, writer, diagnostics, owner: owner);
                }

                writer.WriteLine("finally");
                using(writer.Block())
                {
                    writer.WriteLine("base.Drop();");
                }
            }
            else if(method.Body is not null)
            {
                BodyEmitter.EmitMethodBody(method, method.Body, writer, diagnostics, owner: owner);
            }
        }

        if(closing is not null)
        {
            writer.WriteBlankLine();
            writer.WriteLine(EmitSignature(method, diagnostics, ExplicitName(closing, method.Name))
                + $" => {(method.Modifiers.IsRef ? "ref " : "")}this.{hidden}{ForwardingTypeArguments(method)}({ForwardingArguments(method)});");
        }
    }

    private static void EmitSlotReceiver(Method method, IMistType receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        // The slot preserves the receiver copy that a C# async struct method captures on entry.
        writer.WriteLine(MemberModifierEmitter.Emit(method.Modifiers, emitReadonly: false) + EmitSignature(method, diagnostics, out var name));
        ConstraintEmitter.Emit(Declared(method), writer, liftSlots: true);
        var cell = $"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(receiver))}(this)";
        var arguments = ForwardingArguments(method);
        var tail = arguments.Length == 0 ? "" : ", " + arguments;
        writer.WriteLine($"    => {TypeNameEmitter.StaticOwner(receiver)}.{name}({cell}{tail});");
        writer.WriteBlankLine();
    }

    internal static string? ExplicitName(IMistType? closing, string name)
    {
        return closing is null ? null : $"{TypeNameEmitter.Emit(closing)}.{IdentifierSpelling.Of(name)}";
    }

    private static ClassType? OwnDrop(Method method, MemberType? owner)
    {
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ClassType declaring } && (owner is null || ReferenceEquals(owner, declaring))
            ? declaring
            : null;
    }

    private static bool HidesObjectToString(Method method)
    {
        return method is
        {
            Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0,
            DeclaringType: ConcreteType { Assembly.HasMistSource: true }, DeclaringBlock: null,
        };
    }

    /// <summary>
    /// Refuses the one <c>ref</c> spelling <see cref="EmitSignature"/> cannot resolve. Kept apart from
    /// the signature because that is also spelled for an interface member and for a restated default,
    /// so the report belongs at the sites that OWN a declaration -- restating someone else's must not
    /// report it twice.
    /// </summary>
    internal static void ReportReadonlyRefReturn(
        Method method, Storm.Runtime.SyntaxNode? locationNode, DiagnosticBag diagnostics)
    {
        if(method.Modifiers is { IsRef: true, IsReadonly: true, ReturnsReadonlyRef: false } && locationNode is not null)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.ReadonlyRefReturn, locationNode, null, DiagnosticSnapshot.Symbol(method, method.Name));
        }
    }

    /// <summary>
    /// Everything of a method declaration but its modifiers and its body, shared with the
    /// interface member path in <see cref="TypeEmitter"/> so the two cannot disagree about
    /// what a method's signature contains.
    /// </summary>
    internal static string EmitSignature(
        Method method, DiagnosticBag diagnostics, string? qualifiedName = null, StructType? absorbing = null,
        bool forwardingReceiver = false, string? leadingParameter = null, IMistType? receiver = null)
    {
        return EmitSignature(method, diagnostics, out _, qualifiedName, absorbing, forwardingReceiver, leadingParameter, receiver);
    }

    private static string EmitSignature(
        Method method, DiagnosticBag diagnostics, out string callName, string? qualifiedName = null, StructType? absorbing = null,
        bool forwardingReceiver = false, string? leadingParameter = null, IMistType? receiver = null)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, method.DeclarationNode);
        var returnType = EmitReturnType(method);
        // A specialization declares the pack's expansion in the pack's place and carries the width
        // in its name, exactly as a specialized TYPE does -- and for the same reason: the widths
        // differ in what they declare, so they cannot be one C# method.
        var declared = Kept(method);
        var name = IdentifierSpelling.Of(method.Name);

        if(Monomorph.InScope() is { } monomorph && monomorph.Owns(method.TypeParametersList))
        {
            name = MonomorphSet.SpecializedName(method.Name, monomorph.Widths);
        }
        else if(UnionSpecialization.CurrentMethod() is { } instance && ReferenceEquals(instance.Method, method))
        {
            name = UnionSpecialization.Name(method, instance.Arguments);
        }
        else if(UnionSpecialization.Current() is { } enclosing && UnionSpecialization.CollidingName(method, enclosing) is { } renamed)
        {
            name = renamed;
        }
        else if(AbstractDispatch.DistinctName(method) is { } distinct)
        {
            name = distinct;
        }

        var spelled = declared.Where(parameter => !SlotRoutes.IsValueRouted(parameter)).Select(DependentCarrierNames.Parameter)
            .Concat(SlotLift.Synthesized(declared).Select(slot => slot.Name))
            .ToList();
        var typeParams = spelled.Count > 0 ? $"<{string.Join(", ", spelled)}>" : "";
        var ownerSlots = absorbing is not null
            ? SlotRoutes.Carried(absorbing).Select(slot => $"{SlotRoutes.Keyword(slot)} {StaticHolders.AbsorbingParameter(slot)}")
                .Concat(StaticHolders.AbsorbingFactories(absorbing).Select(factory => ConstructorWitnesses.Parameter(factory, StaticHolders.AbsorbingFactory(factory))))
            : SlotRoutes.HiddenParameters(method is { Modifiers.IsStatic: true, DeclaringType: MemberType declaring } ? SlotRoutes.Carried(declaring) : []);
        var parts = SlotRoutes.HiddenParameters(AbstractDispatch.HiddenSlots(method))
            .Concat(ownerSlots)
            .Concat(SlotRoutes.HiddenParameters(SlotRoutes.Carried(declared)))
            .Concat(DefaultWitnesses.StaticParameters(method).Select(DefaultConstraintWitness.Parameter)).ToList();
        parts.AddRange(DefaultConstraintWitness.Parameters(declared));
        parts.AddRange(method is { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner }
            ? ConstructorWitnesses.Parameters(ConstructorWitnesses.Stored(owner)) : []);
        parts.AddRange(ConstructorWitnesses.Parameters(ConstructorWitnesses.Of(declared)));
        parts.AddRange(ContextKeyWitnesses.Parameters(method));
        var parameters = ParameterEmitter.Emit(method.ParametersList, diagnostics, method: method);

        if(receiver is not null)
        {
            parts.Insert(0, $"{AsyncLentLocations.CellType(TypeNameEmitter.Emit(receiver))} {ReceiverSpelling.Carrier}");
        }

        if(parameters.Length > 0)
        {
            parts.Add(parameters);
        }

        if(forwardingReceiver)
        {
            parts.Insert(0, "ref ǀSelf ǀreceiver");
            typeParams = "<ǀSelf>";
        }
        else if(leadingParameter is not null)
        {
            parts.Insert(0, leadingParameter);
        }

        callName = name + typeParams;
        return $"{returnType} {qualifiedName ?? name}{typeParams}({string.Join(", ", parts)})";
    }

    internal static List<string> ConstraintLines(Method method, ISet<TypeParameter>? released = null)
    {
        return ConstraintEmitter.Lines(Kept(method), liftSlots: true, released: released);
    }

    internal static IEnumerable<IMistType> SignatureTypes(Method method)
    {
        var constraints = method.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList);
        return method.ParametersList.Select(parameter => parameter.Type).Append(method.ReturnType)
            .Concat(constraints.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType))
            .Concat(constraints.OfType<ConstructorConstraint>().SelectMany(constraint => constraint.ParameterTypes));
    }

    internal static Accessibility ClosedSignatureAccessibility(Method method)
    {
        return SignatureTypes(method).Select(TypeNameEmitter.Closed).Select(Declarations.Effective)
            .Aggregate(Accessibility.Public, Declarations.Narrowest);
    }

    private static List<TypeParameter> Declared(Method method)
    {
        return Monomorph.InScope() is { } monomorph && monomorph.Owns(method.TypeParametersList)
            ? [.. monomorph.Parameters(method.TypeParametersList)]
            : method.TypeParametersList;
    }

    private static bool IsCopy(Method method)
    {
        return !(Monomorph.InScope() is { } monomorph && monomorph.Owns(method.TypeParametersList))
            && UnionSpecialization.CurrentMethod() is { } instance && ReferenceEquals(instance.Method, method);
    }

    // The copy is closed over every carried parameter; a value-routed one stays its hidden parameter.
    private static List<TypeParameter> Kept(Method method)
    {
        return IsCopy(method) ? [.. Declared(method).Where(SlotRoutes.IsValueRouted)] : Declared(method);
    }

    internal static string ForwardingTypeArguments(Method slot, Method? answer = null)
    {
        var declared = Declared(slot);
        var parameters = declared.Where(parameter => !SlotRoutes.IsValueRouted(parameter)).Select(DependentCarrierNames.Parameter)
            .Concat(SlotLift.Synthesized(answer is null ? declared : Declared(answer)).Select(slot => slot.Name)).ToList();

        return parameters.Count > 0 ? $"<{string.Join(", ", parameters)}>" : "";
    }

    /// <summary>
    /// What an explicit implementation of <paramref name="slot"/> passes on to <paramref name="answer"/>:
    /// each hidden channel the ANSWER requires, supplied from the slot's parameter of the same identity
    /// -- a default witness by position, a constructor witness by its signature under
    /// <paramref name="closing"/>, a context key by the key -- and synthesized where Mist admitted the
    /// answer without one (a struct promise entails <c>new()</c>); then the declared arguments. An answer
    /// requiring less than its slot leaves the surplus unforwarded, which is the whole point of bridging.
    /// </summary>
    internal static string ForwardingArguments(Method slot, Method? answer = null, TypeSubstitution? closing = null, Func<Parameter, string?>? spell = null)
    {
        var declared = Declared(slot);
        var answering = answer is null ? declared : Declared(answer);
        closing ??= TypeSubstitution.ForParameters(declared, [.. answering]);
        var arguments = SlotRoutes.HiddenNames(SlotRoutes.Carried(declared)).ToList();

        for(var i = 0; i < declared.Count && i < answering.Count; i++)
        {
            if(DefaultConstraintWitness.Constrains(answering[i]))
            {
                arguments.Add(DefaultConstraintWitness.Name(declared[i]));
            }
        }

        var promised = ConstructorWitnesses.Of(declared);

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters(answering, [.. declared])))
        {
            foreach(var required in ConstructorWitnesses.Of(answering))
            {
                var position = answering.IndexOf(required.Parameter);
                var signature = Spelled(required.Signature, TypeSubstitution.Empty);
                var supplied = promised.FirstOrDefault(witness => position >= 0 && ReferenceEquals(witness.Parameter, declared[position])
                    && Spelled(witness.Signature, closing) == signature);

                arguments.Add(supplied is null ? ConstructorWitnesses.DefaultArguments([required])[0] : ConstructorWitnesses.Name(supplied));
            }

            var keys = ContextKeyWitnesses.Keys(slot).Select(key => closing.Apply(key, interner: null)).ToList();
            var ordinals = ContextKeyWitnesses.Ordinals(slot);

            foreach(var key in ContextKeyWitnesses.Keys(answer ?? slot))
            {
                var index = keys.FindIndex(promisedKey => ContextKeys.Same(promisedKey, key));
                arguments.Add(index >= 0 ? ContextKeyWitnesses.Name(ordinals[index]) : ContextKeyWitnesses.Spell(key));
            }
        }

        arguments.AddRange(slot.ParametersList.Select(parameter => spell?.Invoke(parameter) ?? $"{ArgumentKeywords.For(parameter, slot)}{IdentifierSpelling.Of(parameter.Name)}"));
        return string.Join(", ", arguments);
    }

    private static string Spelled(IReadOnlyList<IMistType> signature, TypeSubstitution substitution)
    {
        return string.Join(",", signature.Select(type => TypeNameEmitter.Emit(substitution.Apply(type, interner: null))));
    }

    /// <summary>
    /// Void takes the native C# form rather than Standard.Void, and a promoted method's emitted
    /// return type is a task the model never mentions: see <see cref="AsyncPromotion"/>.
    /// </summary>
    internal static string EmitReturnType(Method method)
    {
        var emitted = AsyncPromotion.IsPromoted(method)
            ? AsyncPromotion.WrapReturn(method.ReturnType)
            : method.ReturnType
            ;

        return OptionalUnion.IsVoid(emitted)
            ? "void"
            : $"{RefKeywords.For(method.Modifiers.IsRef, method.Modifiers.ReturnsReadonlyRef)}{TypeNameEmitter.Emit(emitted)}";
    }
}