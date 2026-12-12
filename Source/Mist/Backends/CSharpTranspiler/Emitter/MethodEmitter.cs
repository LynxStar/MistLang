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
            foreach(var values in LendingOverloads.Forms(method))
            {
                EmitSlotReceiver(method, receiver, writer, diagnostics, values);
            }
        }

        var closing = method.ImplementedClosing;
        var hidden = closing is null ? null : QualifiedCall.HiddenName(method);
        var declared = closing is null ? method.Modifiers : method.Modifiers with { Accessibility = Accessibility.Public };
        var modifiers = MemberModifierEmitter.Emit(receiver is not null ? declared with { IsStatic = true } : declared, receiver is null && emitReadonly, fills)
            + (!fills && closing is null && HidesObjectToString(method) ? "new " : "")
            + (drop is not null && closing is null ? DropInsertion.DropModifier(drop) : "")
            + (AsyncPromotion.EmitsAsync(method) ? "async " : "");

        var first = true;
        foreach(var values in LendingOverloads.Forms(method))
        {
            if(!first)
            {
                writer.WriteBlankLine();
            }

            first = false;
            var signature = EmitSignature(method, diagnostics, out var target, hidden, receiver, values);
            AttributeEmitter.EmitLines(method.DeclaredAttributesList, writer, diagnostics);
            writer.WriteLine(modifiers + signature);
            ConstraintEmitter.Emit(Declared(method), writer, liftSlots: true, overriding: fills);
            if(LendingOverloads.ForwardsToLocation(method, values))
            {
                writer.WriteLine($"    => {(method.Modifiers.IsRef ? "ref " : "")}{target}({ForwardingArguments(method)});");
                continue;
            }

            using var carried = receiver is not null ? ReceiverSpelling.Enter(receiver, qualifiesEveryMember: true, hasCell: true) : null;
            using(writer.Block())
            {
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
                    BodyEmitter.EmitMethodBody(method, method.Body, writer, diagnostics, owner: owner, values: values);
                }
            }
        }

        if(closing is not null)
        {
            var (slot, substitution) = LendingOverloads.Contract(method, closing);
            var name = ExplicitName(closing, method.Name)!;
            foreach(var (signature, arguments) in Forwarders(slot, method, name, diagnostics, substitution))
            {
                writer.WriteBlankLine();
                writer.WriteLine($"{signature} => {(method.Modifiers.IsRef ? "ref " : "")}this.{hidden}{ForwardingTypeArguments(slot, method)}({arguments});");
            }
        }
    }

    private static void EmitSlotReceiver(Method method, IMistType receiver, CSharpWriter writer, DiagnosticBag diagnostics, IReadOnlySet<Parameter>? values)
    {
        // The slot preserves the receiver copy that a C# async struct method captures on entry.
        writer.WriteLine(MemberModifierEmitter.Emit(method.Modifiers, emitReadonly: false) + EmitSignature(method, diagnostics, out var name, values: values));
        ConstraintEmitter.Emit(Declared(method), writer, liftSlots: true);
        var cell = $"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(receiver))}(this)";
        var arguments = ForwardingArguments(method, values: values);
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
    internal static string EmitSignature(Method method, DiagnosticBag diagnostics, string? qualifiedName = null,
        IMistType? receiver = null, IReadOnlySet<Parameter>? values = null)
    {
        return EmitSignature(method, diagnostics, out _, qualifiedName, receiver, values);
    }

    private static string EmitSignature(Method method, DiagnosticBag diagnostics, out string callName, string? qualifiedName = null, IMistType? receiver = null, IReadOnlySet<Parameter>? values = null)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, method.DeclarationNode);
        var returnType = EmitReturnType(method);
        // A specialization declares the pack's expansion in the pack's place and carries the width
        // in its name, exactly as a specialized TYPE does -- and for the same reason: the widths
        // differ in what they declare, so they cannot be one C# method.
        var declared = Declared(method);
        var name = IdentifierSpelling.Of(method.Name);

        if(Monomorph.InScope() is { } monomorph && monomorph.Owns(method.TypeParametersList))
        {
            name = MonomorphSet.SpecializedName(method.Name, monomorph.Widths);
        }
        else if(UnionSpecialization.CurrentMethod() is { } instance && ReferenceEquals(instance.Method, method))
        {
            declared = [];
            name = UnionSpecialization.Name(method.Name, instance.Arguments);
        }
        else if(UnionSpecialization.Current() is { } enclosing && UnionSpecialization.CollidingName(method, enclosing) is { } renamed)
        {
            name = renamed;
        }

        var spelled = declared.Select(DependentCarrierNames.Parameter)
            .Concat(SlotLift.Synthesized(declared).Select(slot => slot.Name))
            .ToList();
        var typeParams = spelled.Count > 0 ? $"<{string.Join(", ", spelled)}>" : "";
        var parts = DefaultWitnesses.StaticParameters(method).Select(DefaultConstraintWitness.Parameter).ToList();
        parts.AddRange(DefaultConstraintWitness.Parameters(declared));
        parts.AddRange(method is { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner }
            ? ConstructorWitnesses.Parameters(ConstructorWitnesses.Stored(owner)) : []);
        parts.AddRange(ConstructorWitnesses.Parameters(ConstructorWitnesses.Of(declared)));
        parts.AddRange(ContextKeyWitnesses.Parameters(method));
        var parameters = ParameterEmitter.Emit(method.ParametersList, diagnostics, method: method, values: values);

        if(receiver is not null)
        {
            parts.Insert(0, $"{AsyncLentLocations.CellType(TypeNameEmitter.Emit(receiver))} {ReceiverSpelling.Carrier}");
        }

        if(parameters.Length > 0)
        {
            parts.Add(parameters);
        }

        callName = (qualifiedName ?? name) + typeParams;
        return $"{returnType} {callName}({string.Join(", ", parts)})";
    }

    internal static List<string> ConstraintLines(Method method)
    {
        return ConstraintEmitter.Lines(Declared(method), liftSlots: true);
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

    internal static IEnumerable<(string Signature, string Arguments)> Forwarders(
        MethodMapping mapping, string name, DiagnosticBag diagnostics)
    {
        var (slot, substitution) = LendingOverloads.Contract(mapping.Target, mapping.Declarer);
        return Forwarders(slot, mapping.Source, name, diagnostics, substitution);
    }

    internal static IEnumerable<(string Signature, string Arguments)> Forwarders(
        Method slot, Method? answer, string name, DiagnosticBag diagnostics, TypeSubstitution? substitution = null,
        bool onlyMismatches = false)
    {
        var closing = substitution is null || answer is null ? null : SlotSignatures.Closing(slot, answer, substitution);
        foreach(var values in LendingOverloads.Forms(slot))
        {
            if(onlyMismatches && answer is not null && !LendingOverloads.NeedsBridge(slot, answer, values))
            {
                continue;
            }

            string signature;
            string arguments;
            using(substitution is null ? null : TypeNameEmitter.Substituting(substitution))
            {
                signature = EmitSignature(slot, diagnostics, name, values: values);
                arguments = ForwardingArguments(slot, answer, closing, values);
            }

            yield return (signature, arguments);
        }
    }

    internal static string ForwardingTypeArguments(Method slot, Method? answer = null)
    {
        var declared = Declared(slot);
        var parameters = declared.Select(DependentCarrierNames.Parameter)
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
    internal static string ForwardingArguments(Method slot, Method? answer = null, TypeSubstitution? closing = null, IReadOnlySet<Parameter>? values = null)
    {
        var declared = Declared(slot);
        var answering = answer is null ? declared : Declared(answer);
        closing ??= TypeSubstitution.ForParameters(declared, [.. answering]);
        var arguments = new List<string>();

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

        for(var i = 0; i < slot.ParametersList.Count; i++)
        {
            arguments.Add(LendingOverloads.Forward(slot, answer, i, values));
        }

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