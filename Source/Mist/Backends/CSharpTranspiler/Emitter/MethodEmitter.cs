using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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

        var fills = EmissionNativeSlots.Fills(method);
        var drop = OwnDrop(method, owner);
        var self = owner ?? method.DeclaringType;
        if(AsyncStructReceiver.DeclarationRefusal(method, self) is { } reason)
        {
            AsyncLentLocations.Refuse(method, method.DeclarationNode ?? method.Body!.Node, reason, diagnostics);
            return;
        }

        var hasStorageForm = AsyncStructReceiver.HasStorageForm(method);
        var closing = method.ImplementedClosing;
        var copy = UnionSpecialization.CopyOf(method);
        var hidden = closing is null ? null : TypeEmitter.AtWidths(method, UnionSpecialization.Copied(QualifiedCall.HiddenName(method), copy));
        var receiver = hasStorageForm || AsyncStructReceiver.NeedsCell(method) ? RespelledGroups.OpenOwner(self!) : null;
        if(receiver is not null && !hasStorageForm && self is StructType structure && AsyncStructReceiver.HasInstanceForm(method, structure))
        {
            EmitSlotReceiver(method, receiver, hidden, writer, diagnostics);
        }

        var declared = StaticCopyReach.Modifiers(method, owner);
        declared = declared with
        {
            Accessibility = closing is null ? MemberAccessibility.Of(declared.Accessibility, self, method) : MemberAccessibility.Widest(method, self!),
        };
        if(copy is not null)
        {
            declared = declared with { Accessibility = UnionSpecialization.CopyAccessibility(method, self, declared.Accessibility) };
        }

        if(hasStorageForm)
        {
            AttributeEmitter.EmitLines(method.DeclaredAttributesList, writer, diagnostics);
            EmitCopyingForm(method, receiver!, hidden, MemberModifierEmitter.Emit(declared, emitReadonly, fills)
                + (!fills && closing is null && HidesObjectToString(method) && !ValueRouteEmitter.RenamesToString(method) ? "new " : ""), fills, writer, diagnostics);
            fills = false;
        }

        var modifiers = MemberModifierEmitter.Emit(receiver is not null ? declared with { IsStatic = true } : declared, receiver is null && emitReadonly, fills,
                MemberAccessibility.Spell(declared.Accessibility, self, method))
            + (!fills && closing is null && HidesObjectToString(method) && !ValueRouteEmitter.RenamesToString(method) ? "new " : "")
            + (drop is not null && closing is null ? DropInsertion.DropModifier(drop) : "")
            + (AsyncPromotion.EmitsAsync(method) ? "async " : "");

        var absorbing = StaticHolders.AbsorbingHolder(method, owner);
        var construction = ConstructionLowering.TracksCall(method) && receiver is null && absorbing is null
            ? ConstructionLowering.CallParameter : null;
        if(construction is not null)
        {
            AttributeEmitter.EmitLines(method.DeclaredAttributesList, writer, diagnostics);
            var original = EmitSignature(method, diagnostics, out var callName, hidden);
            writer.WriteLine((AsyncPromotion.EmitsAsync(method) ? modifiers[..^"async ".Length] : modifiers) + original);
            ConstraintEmitter.Emit(Kept(method), writer, liftSlots: true);
            EmitConstructionForwarder(method, callName, writer);
            writer.WriteBlankLine();
            if(self is not null && method.Name == "Drop" && method.ParametersList.Count == 0
                && ConstructionLowering.TracksDeclaredDrop(self))
            {
                var runtime = ConstructionLowering.Runtime();
                var hiddenDrop = ConstructionLowering.DropName(method.Name);
                writer.WriteLine($"internal {EmitReturnType(method)} {hiddenDrop}({runtime}.State state)");
                writer.WriteLine($"    => {callName}({runtime}.Call.Create().WithReceiver(state));");
                writer.WriteBlankLine();
            }
        }

        var signature = EmitSignature(method, diagnostics, hidden, absorbing: absorbing, receiver: receiver,
            leadingParameter: construction is null ? null : $"{ConstructionLowering.Runtime()}.Call {construction}",
            trackConstruction: construction is not null);
        if(construction is null && !hasStorageForm)
        {
            AttributeEmitter.EmitLines(method.DeclaredAttributesList, writer, diagnostics);
        }

        var emittedModifiers = construction is null ? modifiers
            : MemberModifierEmitter.Emit(declared with { Accessibility = Accessibility.Internal }, emitReadonly)
                + (AsyncPromotion.EmitsAsync(method) ? "async " : "");
        writer.WriteLine(emittedModifiers + signature);
        ConstraintEmitter.Emit(Kept(method), writer, liftSlots: true, overriding: fills);

        using var mutability = ReceiverSpelling.WithReadonly(receiver is null && (emitReadonly || self is StructType { IsReadonly: true }));
        using var carried = receiver is not null ? ReceiverSpelling.Enter(receiver, qualifiesEveryMember: true, hasCell: true,
            isLent: AsyncReceiverSignatures.TakesLoan(AsyncPromotion.Declaration(method))) : null;
        using(writer.Block())
        {
            using var copied = owner is not null && method.Modifiers.IsStatic ? BodyEmitter.CopyingStatics(owner, method.DeclaringType) : null;
            StaticHolderEmitter.Touch(StaticHolders.MethodEntryHolder(method, owner, absorbing), writer, absorbing);

            if(method.Body is not null && drop is not null && DropInsertion.ChainsBaseDrop(method)
                && DropInsertion.BaseDrop((ConcreteType)method.DeclaringType!, DropInsertion.TaskOfDrop(drop) is not null) is { } baseDrop)
            {
                writer.WriteLine("try");
                using(writer.Block())
                {
                    BodyEmitter.EmitMethodBody(method, method.Body, writer, diagnostics, owner: owner, construction: construction);
                }

                writer.WriteLine("finally");
                using(writer.Block())
                {
                    writer.WriteLine(baseDrop);
                }
            }
            else if(method.Body is not null)
            {
                BodyEmitter.EmitMethodBody(method, method.Body, writer, diagnostics, owner: owner, construction: construction);
            }
        }

        var promoted = closing is null ? null : PromotedSlot(method, closing);
        if(promoted is { Slot: var awaited } && self is ConcreteType completer)
        {
            EmitCompletedForm(completer, method, awaited, hidden!, copy, declared.Accessibility, receiver is null && emitReadonly, writer, diagnostics);
        }

        if(self is ConcreteType holding)
        {
            ConfinedDefaultRelays.EmitQualified(holding, method, writer, diagnostics);
        }

        if(closing is not null && AbstractClosingEmitter.Closing(closing) is null && !SlotBridgeEmitter.Implements(method)
            && (self is null || AbsorbedAbstracts.Implements(self, TypeNameEmitter.Closed(closing), method)) && UnionSpecialization.Bridges(closing, method, copy))
        {
            if(self is ConcreteType promoting && promoted is var (completed, closedBy))
            {
                if(!AsyncLentLocations.RefusesSlot(completed, method, diagnostics))
                {
                    using var completing = TypeEmitter.Copying(completed, method, copy);
                    using var widened = Monomorph.InScope() is { } width && width.Owns(method.TypeParametersList)
                        ? Monomorph.For(completed.TypeParametersList, width.Widths)?.Enter() : null;
                    var separated = true;
                    SlotBridgeBody.EmitForwarder(promoting, completed, method, ClosingName(closing, method.DeclaringType), closedBy, [], writer, diagnostics, ref separated);
                }

                return;
            }

            var (slot, substitution) = Contract(method, closing);
            using var bridging = TypeEmitter.Copying(slot, method, copy);
            var name = $"{ClosingName(closing, method.DeclaringType)}.{TypeEmitter.AtWidths(method, UnionSpecialization.Copied(slot, OverloadNames.Answered(method, closing), copy))}";
            var (bridge, arguments) = Forwarder(slot, method, name, diagnostics, substitution);
            writer.WriteBlankLine();
            using var closed = substitution is null ? null : TypeNameEmitter.Substituting(substitution);
            var call = $"this.{hidden}{ForwardingTypeArguments(slot, method)}({arguments})";
            writer.WriteLine($"{bridge} => {GenericReadonlyLoan.ForwardedResult(slot, method, call)};");
        }
    }

    private static (Method Slot, TypeSubstitution Substitution)? PromotedSlot(Method method, IMistType closing)
    {
        if(!AsyncPromotion.IsPromoted(method) || SlotLift.Definition(closing) is not AbstractType definition)
        {
            return null;
        }

        var substitution = TupleNameBridgeEmitter.Closing(method.DeclaringType!, definition, TypeSubstitution.ForReceiver(closing as ConstructedType));
        return definition.MethodsList.Find(slot => slot.Name == method.Name && slot.Modifiers is { IsStatic: false, IsAsync: false }
            && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, slot, method, substitution, TypeSubstitution.Empty, interner: null)) is { } answered
            ? (answered, substitution) : null;
    }

    private static void EmitCompletedForm(
        ConcreteType owner, Method method, Method slot, string hidden, IReadOnlyList<IMistType>? copy, Accessibility accessibility, bool isReadonly,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        _ = EmitSignature(method, diagnostics, out var callName, hidden);
        var signature = EmitSignature(method, diagnostics, out _, TypeEmitter.AtWidths(method, UnionSpecialization.Copied(QualifiedCall.CompletedName(method), copy)), completes: slot);
        var arguments = HiddenParameters(method, Kept(method)).Select(parameter => parameter[(parameter.LastIndexOf(' ') + 1)..])
            .Concat(method.ParametersList.Select((parameter, index) => ForwardArgument(slot, parameter, method, index)));
        writer.WriteBlankLine();
        SlotBridgeBody.Emit(owner, method, writer, string.Join(" ", ConstraintLines(method).Prepend($"{MemberModifierEmitter.Spell(accessibility)}{(isReadonly ? "readonly " : "")}{signature}")),
            callName, string.Join(", ", arguments));
    }

    internal static void EmitConstructionForwarder(Method method, string callName, CSharpWriter writer, string prefix = "", IEnumerable<string>? hidden = null)
    {
        var parts = (hidden ?? HiddenParameters(method, Kept(method))).Select(parameter => parameter[(parameter.LastIndexOf(' ') + 1)..]).ToList();
        parts.AddRange(method.ParametersList.Select((parameter, index) =>
        {
            var argument = ForwardArgument(method, parameter, null, index);
            return ConstructionLowering.RefParameter(parameter) is { } flag ? $"{argument}, ref {flag}" : argument;
        }));
        var receive = $"{ConstructionLowering.Runtime()}.Receive()";
        var forwarded = parts.Count == 0 ? "" : ", " + string.Join(", ", parts);

        var reference = EmitReturnType(method).StartsWith("ref ", StringComparison.Ordinal) ? "ref " : "";
        if(!method.ParametersList.Any(parameter => ConstructionLowering.RefParameter(parameter) is not null))
        {
            writer.WriteLine($"    => {reference}{callName}({prefix}{receive}{forwarded});");
            return;
        }

        using(writer.Block())
        {
            var call = ConstructionLowering.CallParameter;
            writer.WriteLine($"var {call} = {receive};");
            EmitReceivedReferences(method, call, writer);
            var lead = OptionalUnion.IsVoid(method.ReturnType) ? "" : $"return {reference}";
            writer.WriteLine($"{lead}{callName}({prefix}{call}{forwarded});");
        }
    }

    internal static void EmitReceivedReferences(Method method, string call, CSharpWriter writer)
    {
        for(var index = 0; index < method.ParametersList.Count; index++)
        {
            if(ConstructionLowering.RefParameter(method.ParametersList[index]) is { } flag)
            {
                writer.WriteLine($"{ConstructionLowering.Runtime()}.State {flag}ǀfallback = true;");
                writer.WriteLine($"ref var {flag} = ref {call}.Reference({index}, ref {flag}ǀfallback);");
            }
        }
    }

    private static void EmitSlotReceiver(Method method, IMistType receiver, string? hidden, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        // The slot preserves the receiver copy that a C# async struct method captures on entry.
        var accessibility = hidden is null ? MemberAccessibility.Of(method.Modifiers.Accessibility, method.DeclaringType, method)
            : MemberAccessibility.Widest(method, method.DeclaringType!);
        if(UnionSpecialization.CopyOf(method) is not null)
        {
            accessibility = UnionSpecialization.CopyAccessibility(method, method.DeclaringType, accessibility);
        }

        writer.WriteLine(MemberModifierEmitter.Emit(method.Modifiers with { Accessibility = accessibility }, emitReadonly: false) + EmitSignature(method, diagnostics, out var name, hidden));
        ConstraintEmitter.Emit(Declared(method), writer, liftSlots: true);
        var cell = BodyEmitter.AsReceiverLoan($"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(receiver))}(this)", receiver, AsyncPromotion.Declaration(method));
        var arguments = ForwardingArguments(method);
        var tail = arguments.Length == 0 ? "" : ", " + arguments;
        writer.WriteLine($"    => {TypeNameEmitter.Emit(receiver)}.{name}({cell}{tail});");
        writer.WriteBlankLine();
    }

    internal static void EmitCopyingForm(
        Method method, IMistType receiver, string? name, string modifiers, bool fills, CSharpWriter writer, DiagnosticBag diagnostics, Method? member = null)
    {
        writer.WriteLine(modifiers + EmitSignature(method, diagnostics, out var callName, name));
        ConstraintEmitter.Emit(Kept(method), writer, liftSlots: true, overriding: fills);
        var type = TypeNameEmitter.Emit(receiver);
        var arguments = HiddenParameters(method, Kept(method)).Select(parameter => parameter[(parameter.LastIndexOf(' ') + 1)..])
            .Concat(method.ParametersList.Select((parameter, index) => ForwardArgument(method, parameter, null, index)))
            .Prepend(BodyEmitter.AsReceiverLoan($"new {AsyncLentLocations.CellType(type)}(this)", receiver, member ?? AsyncPromotion.Declaration(method)));
        writer.WriteLine($"    => {type}.{callName}({string.Join(", ", arguments)});");
        writer.WriteBlankLine();
    }

    internal static string ClosingName(IMistType closing, MemberType? owner)
    {
        return TypeNameEmitter.Emit((owner is null ? null : SlotLift.Base(closing, owner)) ?? closing);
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
    /// A source declaration walk gives every flattened, cloned or specialized copy the same owner.
    /// </summary>
    internal static void ReportReadonlyRefReturns(IEnumerable<DeclaredType> declarations, DiagnosticBag diagnostics)
    {
        foreach(var declaration in declarations)
        {
            if(declaration is ConcreteType { CloneSource: not null } || declaration is not MemberType owner
                || !TypeEmitter.ProducesDeclaration(owner))
            {
                continue;
            }

            // A nested declaration's wrapper leaves the source origin on the parsed type body.
            Storm.Runtime.SyntaxNode? locationNode = owner.DeclarationNode is BodyTypeTypeDeclarationNode { Origin: null, TypeBody: { } body }
                ? body
                : owner.DeclarationNode;
            foreach(var method in owner.MethodsList)
            {
                ReportReadonlyRefReturn(method, locationNode, diagnostics);
            }

            ReportReadonlyRefReturns(owner.NestedTypes.OfType<DeclaredType>(), diagnostics);
        }
    }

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
        bool forwardingReceiver = false, string? leadingParameter = null, IMistType? receiver = null, bool trackConstruction = false, string? leadingTypeParameter = null,
        SignatureErasure? erasure = null)
    {
        return EmitSignature(method, diagnostics, out _, qualifiedName, absorbing, forwardingReceiver, leadingParameter, receiver, trackConstruction, leadingTypeParameter, erasure);
    }

    internal static string EmitSignature(
        Method method, DiagnosticBag diagnostics, out string callName, string? qualifiedName = null, StructType? absorbing = null,
        bool forwardingReceiver = false, string? leadingParameter = null, IMistType? receiver = null, bool trackConstruction = false, string? leadingTypeParameter = null,
        SignatureErasure? erasure = null, Method? completes = null)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, method.DeclarationNode);
        var returnType = erasure?.Returned ?? EmitReturnType(method, completed: completes is not null);
        var declared = Kept(method);
        var name = IdentifierSpelling.Of(method.Name);

        if(Monomorph.InScope() is { } monomorph && monomorph.Owns(method.TypeParametersList))
        {
            name = MonomorphSet.SpecializedName(OverloadNames.Copied(method), monomorph.Widths);
        }
        else if(UnionSpecialization.CopyOf(method) is { } copied)
        {
            name = UnionSpecialization.Name(method, copied);
        }
        else if(AbstractDispatch.DistinctName(method) is { } distinct)
        {
            name = distinct;
        }

        var spelled = declared.Where(parameter => !SlotRoutes.IsValueRouted(parameter)).Select(DependentCarrierNames.Parameter)
            .Concat(SlotLift.Synthesized(declared).Select(DependentCarrierNames.Parameter))
            .ToList();
        if(leadingTypeParameter is not null)
        {
            spelled.Insert(0, leadingTypeParameter);
        }

        var typeParams = spelled.Count > 0 ? $"<{string.Join(", ", spelled)}>" : "";
        var parts = HiddenParameters(method, declared, absorbing);
        _ = parts.RemoveAll(part => erasure?.Hidden.Contains(part[(part.LastIndexOf(' ') + 1)..]) == true);
        var parameters = ParameterEmitter.Emit(method.ParametersList, diagnostics, method: completes ?? method, trackConstruction: trackConstruction, erased: erasure?.Parameters);

        if(receiver is not null)
        {
            parts.Insert(0, $"{BodyEmitter.AsyncReceiverLoanType(receiver, AsyncPromotion.Declaration(method))} {ReceiverSpelling.Carrier}");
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

        callName = (qualifiedName ?? name) + typeParams;
        return $"{returnType} {callName}({string.Join(", ", parts)})";
    }

    internal static bool HidesParameters(Method method)
    {
        return HiddenParameters(method).Count > 0;
    }

    internal static bool TakesOnlyDeclared(Method method)
    {
        return !HidesParameters(method);
    }

    internal static List<string> HiddenParameters(Method method)
    {
        return HiddenParameters(method, Kept(method));
    }

    private static List<string> HiddenParameters(Method method, IReadOnlyList<TypeParameter> declared, StructType? absorbing = null)
    {
        var ownerSlots = absorbing is not null
            ? SlotRoutes.Carried(absorbing).Select(slot => $"{SlotRoutes.Keyword(slot)} {StaticHolders.AbsorbingParameter(slot)}")
                .Concat(StaticHolders.AbsorbingFactories(absorbing).Select(factory => ConstructorWitnesses.Parameter(factory, StaticHolders.AbsorbingFactory(factory))))
            : method is { Modifiers.IsStatic: true, DeclaringType: MemberType declaring }
                ? SlotRoutes.Carried(declaring).Select(slot => $"{StaticHolders.SlotTypeIn(slot, declaring)} {SlotRoutes.Hidden(slot)}")
                : [];
        var parts = SlotRoutes.HiddenParameters(AbstractDispatch.HiddenSlots(method))
            .Concat(ownerSlots)
            .Concat(SlotRoutes.HiddenParameters(SlotRoutes.Carried(Declared(method))))
            .Concat(DefaultWitnesses.StaticParameters(method).Select(DefaultConstraintWitness.Parameter)).ToList();
        parts.AddRange(DefaultConstraintWitness.Parameters(declared));
        parts.AddRange(method is { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner }
            ? ConstructorWitnesses.Parameters(ConstructorWitnesses.Stored(owner)) : []);
        parts.AddRange(ConstructorWitnesses.Parameters(ConstructorWitnesses.Of(declared)));
        parts.AddRange(ContextKeyWitnesses.Parameters(method));
        return parts;
    }

    internal static List<string> ConstraintLines(Method method, ISet<TypeParameter>? released = null, bool overriding = false)
    {
        return ConstraintEmitter.Lines(Kept(method), liftSlots: true, overriding: overriding, released: released);
    }

    internal static IEnumerable<IMistType> SignatureTypes(Method method)
    {
        return SignatureTypes(method, method.TypeParametersList);
    }

    internal static IEnumerable<IMistType> SignatureTypes(Method method, IEnumerable<TypeParameter> declared)
    {
        return method.ParametersList.Select(parameter => parameter.Type).Append(method.ReturnType).Concat(ConstraintEmitter.Types(declared));
    }

    internal static Accessibility CopyAccess(Method method, MemberType? owner)
    {
        return UnionSpecialization.CopyOf(method) is null ? Accessibility.Public : UnionSpecialization.CopyAccessibility(method, owner, Accessibility.Public);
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
            && UnionSpecialization.CopyOf(method) is not null;
    }

    // The copy is closed over every carried parameter; a value-routed one stays its hidden parameter.
    private static List<TypeParameter> Kept(Method method)
    {
        return IsCopy(method) ? [.. Declared(method).Where(SlotRoutes.IsValueRouted)] : Declared(method);
    }

    private static bool IsKept(Method method, TypeParameter parameter)
    {
        return !IsCopy(method) || SlotRoutes.IsValueRouted(parameter);
    }

    internal static (Method Slot, TypeSubstitution? Substitution) Contract(Method member, IMistType declarer)
    {
        if(declarer is ConstructedType { Definition: AbstractType contract } closing)
        {
            var substitution = TypeSubstitution.ForReceiver(closing);
            var slot = contract.MethodsList.Find(candidate => candidate.Name == member.Name
                && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, candidate, member, substitution, TypeSubstitution.Empty, interner: null)
                && (candidate.ParametersList.Exists(parameter => LendingConvention.BorrowsTypeParameter(parameter)
                    || GenericReadonlyLoan.Applies(parameter, candidate))
                    || PackSlotBridgeEmitter.Arguments(candidate, substitution) is not null
                    || ConstraintSlotBridgeEmitter.NeedsNominalBridge(candidate, member,
                        SlotSignatures.Closing(candidate, member, substitution), TypeSubstitution.Empty)));
            if(slot is not null)
            {
                return (slot, substitution);
            }
        }

        return TupleNameBridgeEmitter.Qualified(member, declarer) is var (named, closed) ? (named, closed)
            : (member, SignatureTypes(member).Select(type => SlotLift.BoundClosing(TaskResult.Of(type) ?? type, declarer)).FirstOrDefault(found => found is not null));
    }

    internal static (string Signature, string Arguments) Forwarder(MethodMapping mapping, string name, DiagnosticBag diagnostics)
    {
        var (slot, substitution) = Contract(mapping.Target, mapping.Declarer);
        return Forwarder(slot, mapping.Source, name, diagnostics, substitution);
    }

    internal static (string Signature, string Arguments) Forwarder(
        Method slot, Method? answer, string name, DiagnosticBag diagnostics, TypeSubstitution? substitution = null, string? unpacked = null, Func<Parameter, string?>? spell = null)
    {
        var closing = substitution is null || answer is null ? null : SlotSignatures.Closing(slot, answer, substitution);
        using var closed = substitution is null ? null : TypeNameEmitter.Substituting(substitution, abstractSignature: slot.DeclaringType is AbstractType);
        unpacked ??= substitution is null ? null : PackSlotBridgeEmitter.Arguments(slot, substitution, answer);
        return (EmitSignature(slot, diagnostics, name), ForwardingArguments(slot, answer, closing, spell, unpacked));
    }

    internal static string ForwardingTypeArguments(Method slot, Method? answer = null)
    {
        var declared = Kept(slot);
        var associated = answer is null ? SlotLift.Synthesized(declared) : SlotLift.Forwarded(declared, Kept(answer));
        var parameters = declared.Where(parameter => !SlotRoutes.IsValueRouted(parameter)).Select(DependentCarrierNames.Parameter)
            .Concat(associated.Select(TypeNameEmitter.Emit)).ToList();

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
    internal static string ForwardingArguments(
        Method slot, Method? answer = null, TypeSubstitution? closing = null, Func<Parameter, string?>? spell = null, string? unpacked = null, bool hides = true)
    {
        var declared = Declared(slot);
        var answering = answer is null ? declared : Declared(answer);
        closing ??= TypeSubstitution.ForParameters(declared, [.. answering]);
        var arguments = SlotRoutes.HiddenNames(SlotRoutes.Carried(declared)).ToList();

        for(var i = 0; i < declared.Count && i < answering.Count; i++)
        {
            if(DefaultConstraintWitness.Constrains(answering[i]) && IsKept(answer ?? slot, answering[i]))
            {
                arguments.Add(DefaultConstraintWitness.Name(declared[i]));
            }
        }

        var promised = ConstructorWitnesses.Of(declared);

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters(answering, [.. declared])))
        {
            foreach(var required in ConstructorWitnesses.Of(answering).Where(witness => IsKept(answer ?? slot, witness.Parameter)))
            {
                var position = answering.IndexOf(ConstructorWitnesses.Receiver(required.Parameter));
                var signature = Spelled(required.Signature, TypeSubstitution.Empty);
                var supplied = promised.FirstOrDefault(witness => position >= 0 && ReferenceEquals(ConstructorWitnesses.Receiver(witness.Parameter), declared[position])
                    && ConstructorWitnesses.IsSameSlot(witness.Parameter, required.Parameter)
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

        if(!hides)
        {
            arguments.Clear();
        }

        if(unpacked is not null)
        {
            return string.Join(", ", unpacked.Length > 0 ? arguments.Append(unpacked) : arguments);
        }

        for(var i = 0; i < slot.ParametersList.Count; i++)
        {
            var parameter = slot.ParametersList[i];
            arguments.Add(spell?.Invoke(parameter) ?? ForwardArgument(slot, parameter, answer, i));
        }

        return string.Join(", ", arguments);
    }

    internal static string ForwardArgument(Method slot, Parameter parameter, Method? answer, int index)
    {
        var name = IdentifierSpelling.Of(parameter.Name);
        if(answer is null || index >= answer.ParametersList.Count)
        {
            return ArgumentKeywords.Prefix(parameter, slot) + name;
        }

        var target = answer.ParametersList[index];
        var incomingGeneric = BorrowedCarrier.PassesLoan(parameter, slot) && GenericReadonlyLoan.Applies(parameter, slot);
        var outgoingGeneric = BorrowedCarrier.PassesLoan(target, answer) && GenericReadonlyLoan.Applies(target, answer);
        var incomingCell = AsyncLentLocations.TakesCell(slot, parameter);
        var incomingProjection = BodyEmitter.AsyncLoanProjection.Of(slot, parameter);
        if(AsyncLentLocations.TakesCell(answer, target))
        {
            var source = incomingGeneric || incomingCell ? $"{name}.Value" : name;
            if(BodyEmitter.AsyncLoanProjection.Of(answer, target) is { } projection)
            {
                if(incomingProjection?.IsOptional == projection.IsOptional)
                {
                    return name;
                }

                var type = projection.Type();
                if(projection.IsOptional)
                {
                    return incomingCell ? $"{type}.FromOptional(() => ref {source})" : $"{type}.HoldOptional({source})";
                }

                return incomingCell ? $"new {type}(() => ref {source})" : $"{type}.Hold({source})";
            }

            return incomingCell && incomingProjection is null
                ? name : $"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(parameter.Type))}({source})";
        }

        if(incomingProjection is { IsOptional: true } && BorrowedCarrier.PassesLoan(target, answer))
        {
            var loan = BodyEmitter.StackOptionalLoan(name, parameter.Type, BorrowedCarrier.IsReadonly(target));
            return outgoingGeneric ? $"{loan}.AsGenericLoan()" : loan;
        }

        if(incomingGeneric && !outgoingGeneric)
        {
            return BorrowedCarrier.PassesLoan(target, answer)
                ? $"{BorrowedCarrier.Type(parameter.Type, readOnly: true)}.FromGenericLoan({name})"
                : ArgumentKeywords.Prefix(target, answer) + name + ".ReadonlyNative";
        }

        if(outgoingGeneric && !incomingGeneric)
        {
            var source = incomingCell ? $"{name}.Value" : name;
            return BorrowedCarrier.PassesLoan(parameter, slot)
                ? $"{name}.AsGenericLoan()"
                : $"new {GenericReadonlyLoan.Type(parameter.Type)}(in {source})";
        }

        return ArgumentKeywords.Prefix(target, answer) + name + (incomingCell ? ".Value" : "");
    }

    private static string Spelled(IReadOnlyList<IMistType> signature, TypeSubstitution substitution)
    {
        return string.Join(",", signature.Select(type => TypeNameEmitter.Emit(substitution.Apply(type, interner: null))));
    }

    internal static string EmitReturnType(Method method, bool completed = false)
    {
        var emitted = !completed && AsyncPromotion.IsPromoted(method)
            ? AsyncPromotion.WrapReturn(method.ReturnType)
            : method.ReturnType
            ;

        if(GenericReadonlyLoan.ReturnsLoan(method))
        {
            return GenericReadonlyLoan.Type(emitted);
        }

        return OptionalUnion.IsVoid(emitted)
            ? "void"
            : $"{RefKeywords.For(method.Modifiers.IsRef, method.Modifiers.ReturnsReadonlyRef)}{TypeNameEmitter.Emit(emitted)}";
    }
}