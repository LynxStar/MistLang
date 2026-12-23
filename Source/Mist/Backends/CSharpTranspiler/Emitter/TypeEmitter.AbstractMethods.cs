using System.Diagnostics.CodeAnalysis;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeEmitter
{
    /// <summary>
    /// No accessibility modifier: C# interface members are implicitly public. Only a copy closed by a type less visible
    /// than the interface is written with one. A C# default interface method is
    /// reachable on exactly the abstract-typed references Mist expects a default on, and a concrete-typed one
    /// reaches it through <see cref="DefaultMemberDuplication"/>. A default of a member that differs by value, or
    /// one C# would let a member of <c>object</c> answer, keeps its body in a non-virtual copy the virtual member
    /// forwards to, so an implementing type can reach it for the closings the default answers.
    /// </summary>
    internal static void EmitInterfaceMethod(Method method, CSharpWriter writer, DiagnosticBag diagnostics, bool hides = false)
    {
        var access = MemberAccessibility.Of(Accessibility.Public, method.DeclaringType, method);
        if(UnionSpecialization.CopyOf(method) is not null)
        {
            access = UnionSpecialization.CopyAccessibility(method, method.DeclaringType, access);
        }

        var hiding = hides ? "new " : "";
        var prefix = (access == Accessibility.Public ? "" : MemberModifierEmitter.Spell(access)) + hiding;
        if(ConstructionLowering.TracksAbstractDispatch(method))
        {
            var runtime = ConstructionLowering.Runtime();
            var signature = MethodEmitter.EmitSignature(method, diagnostics, out var name,
                leadingParameter: $"{runtime}.Call {ConstructionLowering.CallParameter}", trackConstruction: true);
            WriteHeader($"internal {hiding}{signature}", MethodEmitter.ConstraintLines(method), writer);
            using(writer.Block())
            {
                ConstructionDispatch.EmitReferenceLinks(method, writer);
                writer.WriteLine($"using var ǀdispatch = new {runtime}.DispatchScope({ConstructionLowering.CallParameter}.WithBoxedReceiver(this));");
                writer.WriteLine($"{AbstractDispatch.Returning(signature)}{name}({AbstractDispatch.DefaultArguments(method)});");
            }

            writer.WriteBlankLine();
            if(ConstructionDispatch.HasConstrainedCalls(method))
            {
                ConstructionDispatch.EmitConstrainedMethod(method, hiding, writer, diagnostics);
            }
        }

        AttributeEmitter.EmitLines(method.DeclaredAttributesList, writer, diagnostics);
        if(method.Body is not null && (AbstractDispatch.Dispatched(method) || DefaultMemberDuplication.KeepsBody(method)))
        {
            var signature = MethodEmitter.EmitSignature(method, diagnostics);
            WriteHeader(prefix + signature, MethodEmitter.ConstraintLines(method), writer);
            using(writer.Block())
            {
                writer.WriteLine($"{AbstractDispatch.Returning(signature)}{AbstractDispatch.DefaultName(method)}{MethodEmitter.ForwardingTypeArguments(method)}({AbstractDispatch.DefaultArguments(method)});");
            }

            writer.WriteBlankLine();
            EmitSlot(method, writer, diagnostics, prefix + "sealed ", AbstractDispatch.DefaultName(method));
            return;
        }

        EmitSlot(method, writer, diagnostics, prefix);
    }

    private static void EmitSlot(Method method, CSharpWriter writer, DiagnosticBag diagnostics, string prefix,
        string? name = null, MemberType? owner = null, bool constraints = true, bool abstractSignature = false,
        StoredDefaults.Entry? stored = null, IMistType? cell = null)
    {
        if(stored is { Member.Modifiers.IsAsync: false })
        {
            EmitSlot(method, writer, diagnostics, prefix, name, owner, constraints, abstractSignature);
            writer.WriteBlankLine();
        }

        var receiver = stored is null ? cell : RespelledGroups.OpenOwner(stored.Receiver);
        var lent = stored?.Member ?? AsyncPromotion.Declaration(method);
        var released = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        string signature;
        List<string> lines;
        using(abstractSignature ? TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true) : null)
        {
            if(stored is not null)
            {
                if(stored.Member.Modifiers.IsAsync)
                {
                    MethodEmitter.EmitCopyingForm(method, receiver!, name, prefix, fills: false, writer, diagnostics, stored.Member);
                }

                prefix += "static ";
            }

            signature = MethodEmitter.EmitSignature(method, diagnostics, name,
                leadingParameter: receiver is null ? null : $"{BodyEmitter.AsyncReceiverLoanType(receiver, lent)} {ReceiverSpelling.Carrier}");
            lines = constraints ? MethodEmitter.ConstraintLines(method, released) : [];
        }

        var asynchronous = method.Body is not null && method.Modifiers.IsAsync ? "async " : "";
        var end = method.Body is null && lines.Count == 0 ? ";" : "";
        writer.WriteLine($"{prefix}{asynchronous}{signature}{end}");
        writer.Indent();
        for(var i = 0; i < lines.Count; i++)
        {
            writer.WriteLine(method.Body is null && i == lines.Count - 1 ? $"{lines[i]};" : lines[i]);
        }

        writer.Dedent();
        if(method.Body is null)
        {
            return;
        }

        using(writer.Block())
        using(BodyEmitter.Releasing(released))
        using(receiver is null ? null : ReceiverSpelling.Enter(receiver, qualifiesEveryMember: true, hasCell: true, isLent: AsyncReceiverSignatures.TakesLoan(lent)))
        {
            EmitDefaultBody(method, writer, diagnostics, owner);
        }
    }

    /// <summary>
    /// The default's body runs in the interface, where its names mean what the abstract gave them. A struct hands it one
    /// boxed copy and takes that copy back, so what the body writes stays in the struct.
    /// </summary>
    private static void EmitForwardedDefault(Method method, IMistType closing, ConcreteType owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, owner) ?? closing);
        var call = $"{AbstractDispatch.DefaultName(method)}({AbstractDispatch.DefaultArguments(method)});";
        using(TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true))
        {
            writer.WriteLine(MethodEmitter.EmitSignature(method, diagnostics, $"{spelled}.{OverloadNames.Spelled(method)}"));
        }

        using(writer.Block())
        {
            if(owner is not StructType { IsReadonly: false })
            {
                writer.WriteLine($"return (({spelled})this).{call}");
                return;
            }

            var receiver = IdentifierSpelling.Generated("__mistReceiver", "");
            writer.WriteLine($"{spelled} {receiver} = this;");
            writer.WriteLine("try");
            using(writer.Block())
            {
                writer.WriteLine($"return {receiver}.{call}");
            }

            writer.WriteLine("finally");
            using(writer.Block())
            {
                writer.WriteLine($"this = ({EmitTypeName(owner)}){receiver};");
            }
        }
    }

    private static void EmitSelfRunDefault(RestatedDefault entry, ConcreteType owner,
        HashSet<(Method Slot, string Signature)> explicitDispatchers, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var method = entry.Method;
        var closing = TypeNameEmitter.Emit(SlotLift.Base(entry.Closing, owner) ?? entry.Closing);
        var arguments = MethodEmitter.ForwardingArguments(method);
        var call = entry.SelfName + AsyncSlotReceiver.WithReceiver(TypeNameEmitter.Emit(RespelledGroups.OpenOwner(owner)), MethodEmitter.ForwardingTypeArguments(method))
            + $"(ref this{(arguments.Length == 0 ? "" : ", ")}{arguments});";
        if(entry.GeneratedName is { } generated)
        {
            if(entry.AnswersClosing)
            {
                EmitClosingForwarder(method, entry.Closing, owner, generated, explicitDispatchers, writer, diagnostics);
            }

            WriteHeader(MemberModifierEmitter.Spell(GeneratedAccessibility(method) ?? MemberAccessibility.Widest(method, owner)) + MethodEmitter.EmitSignature(method, diagnostics, generated), MethodEmitter.ConstraintLines(method), writer);
        }
        else
        {
            using var slot = TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true);
            writer.WriteLine(MethodEmitter.EmitSignature(method, diagnostics, $"{closing}.{OverloadNames.Spelled(method)}"));
        }

        writer.WriteLine($"    => {call}");
        writer.WriteBlankLine();

        var released = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var self = SelfRunDefaults.Self.Name;
        var signature = MethodEmitter.EmitSignature(method, diagnostics, entry.SelfName,
            leadingParameter: $"ref {self} {ReceiverSpelling.Carrier}", leadingTypeParameter: self);
        WriteHeader($"private static {signature}", [$"where {self} : {closing}", .. MethodEmitter.ConstraintLines(method, released)], writer);
        using(writer.Block())
        using(BodyEmitter.Releasing(released))
        using(ReceiverSpelling.Enter(SelfRunDefaults.Self, qualifiesEveryMember: true))
        {
            EmitDefaultBody(method, writer, diagnostics);
        }
    }

    private static void EmitUnreachedDefault(Method method, IMistType closing, ConcreteType owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var signature = TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true);
        var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, owner) ?? closing);
        writer.WriteLine($"{MethodEmitter.EmitSignature(method, diagnostics, $"{spelled}.{AtWidths(method, OverloadNames.Spelled(method))}")} => throw new {TypeNames.Of("System.Diagnostics.UnreachableException")}();");
    }

    internal static IReadOnlyList<Monomorph?> RestatedWidths(Method method, VariadicUseRegistry? uses, MemberType writer)
    {
        return uses is null || Monomorph.PacksIn(method.TypeParametersList).Count == 0 || UnionSpecialization.Specializes(method)
            ? [null]
            : [.. MonomorphSet.MethodSpecializations(method, uses, writer)];
    }

    [return: NotNullIfNotNull(nameof(name))]
    internal static string? AtWidths(Method method, string? name)
    {
        return name is not null && Monomorph.InScope() is { } monomorph && monomorph.Owns(method.TypeParametersList)
            ? MonomorphSet.SpecializedName(name, monomorph.Widths)
            : name;
    }

    internal static void EmitDefaultBody(Method method, CSharpWriter writer, DiagnosticBag diagnostics, MemberType? owner = null)
    {
        using var closing = owner is null ? null : TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true);
        var construction = ConstructionLowering.TracksAbstractDispatch(method) ? ConstructionLowering.CallParameter : null;
        if(construction is not null)
        {
            writer.WriteLine($"var {construction} = {ConstructionLowering.Runtime()}.Receive();");
            MethodEmitter.EmitReceivedReferences(method, construction, writer);
        }

        if(method.Modifiers.IsAsync)
        {
            BodyEmitter.EmitMethodBody(method, method.Body!, writer, diagnostics, owner: owner, construction: construction);
        }
        else
        {
            BodyEmitter.EmitSynchronousMethodBody(method, method.Body!, writer, diagnostics, owner: owner, construction: construction);
        }
    }
}