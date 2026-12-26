using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Separate from <see cref="TypeEmitter"/> because a block is not a type: it declares none, is
/// registered by receiver rather than by name, and its members become STATIC methods on a class the
/// user never wrote. Sharing the type path would mean teaching every arm of it about a declaration
/// that has no accessibility, no base, no nested types and no conformances.
/// </summary>
internal static class ExtensionBlockEmitter
{
    public static void Emit(
        ExtensionBlock block, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        VariadicUseRegistry? uses = null, MemberType? holder = null)
    {
        if(block.ResolvedReceiverType is not { } receiver)
        {
            return;
        }

        if(anyEmitted)
        {
            writer.WriteBlankLine();
        }

        anyEmitted = true;

        // NON-GENERIC, always. C# requires an extension method's containing class to be non-generic,
        // so a block's own type parameters cannot live here; they are hoisted onto each member below.
        writer.WriteLine($"{(holder is null ? "public" : "private protected")} static class {block.CarrierName}");
        using var relaying = HiddenSlotRelays.Enter();
        using(writer.Block())
        {
            var first = true;

            foreach(var method in block.MethodsList.Where(method => !ClrCatch.Is(method) && !ClrCatch.IsKeyTable(method)))
            {
                if(UnionSpecialization.Specializes(method))
                {
                    foreach(var arguments in heldHere(method))
                    {
                        using var opening = TypeNameEmitter.Opening(UnionSpecialization.OpenedIn(method, arguments));
                        using var specializing = TypeEmitter.Specializing(method, arguments);
                        EmitMember(method, block, receiver, writer, diagnostics, ref first, isNested: holder is not null);
                    }

                    continue;
                }

                if(holder is not null)
                {
                    continue;
                }

                foreach(var monomorph in MonomorphSet.MethodSpecializations(method, uses ?? new VariadicUseRegistry()))
                {
                    using(monomorph.Enter())
                    {
                        EmitMember(method, block, receiver, writer, diagnostics, ref first);
                    }
                }

                if(Monomorph.PacksIn(method.TypeParametersList).Count == 0)
                {
                    EmitMember(method, block, receiver, writer, diagnostics, ref first);
                }
            }

            foreach(var property in block.PropertiesList)
            {
                var getter = ExtensionPropertyCalls.Getter(property, block, property.Type, closing: null);
                if(!UnionSpecialization.Specializes(getter))
                {
                    if(holder is null)
                    {
                        EmitProperty(property, block, receiver, writer, diagnostics, ref first);
                    }

                    continue;
                }

                foreach(var arguments in heldHere(getter))
                {
                    var confined = UnionSpecialization.OpenedIn(getter, arguments);
                    using var opening = TypeNameEmitter.Opening(confined);
                    using var specializing = TypeEmitter.Specializing(getter, arguments);
                    EmitProperty(property, block, receiver, writer, diagnostics, ref first, UnionSpecialization.Name(getter, arguments), isNested: holder is not null, confined);
                }
            }

            if(holder is null)
            {
                UnknownLocationRelays.Emit(block, writer, diagnostics);
            }

            HiddenSlotRelays.Emit(writer);
        }

        IEnumerable<IReadOnlyList<IMistType>> heldHere(Method method)
        {
            return UnionSpecialization.InstancesOf(method).Where(arguments => ReferenceEquals(UnionSpecialization.HolderOf(method, arguments), holder));
        }
    }

    private static void EmitMember(
        Method method,
        ExtensionBlock block,
        IMistType receiver,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ref bool first,
        bool isNested = false)
    {
        Separate(writer, ref first);

        var returnType = MethodEmitter.EmitReturnType(method);
        var asyncModifier = AsyncPromotion.EmitsAsync(method) ? "async " : "";
        if(AsyncLentLocations.AsyncBody(method) is not null && StructReceivers.ByLocation(method))
        {
            AsyncLentLocations.RefuseReceiver(method, diagnostics);
        }

        var specialized = UnionSpecialization.CurrentMethod();
        var declared = specialized is not null
            ? method.TypeParametersList.Where(SlotRoutes.IsValueRouted).ToList()
            : Monomorph.InScope()?.Parameters(method.TypeParametersList) ?? method.TypeParametersList;
        var blockCopy = UnionSpecialization.BlockCopyParameters(method);
        var typeParameters = blockCopy is null ? block.TypeParametersList.Concat(declared).ToList() : blockCopy.Where(SlotRoutes.IsValueRouted).ToList();
        var name = OverloadNames.Spelled(method);
        if(specialized is not null)
        {
            name = UnionSpecialization.Name(method, specialized.Arguments);
        }
        else if(Monomorph.InScope() is { } monomorph && monomorph.Owns(method.TypeParametersList))
        {
            name = MonomorphSet.SpecializedName(method.Name, monomorph.Widths);
        }

        var parameters = SlotRoutes.HiddenParameters(SlotRoutes.Carried(blockCopy ?? (specialized is null ? typeParameters : CarrierTypeParameters(method, block)))).ToList();
        parameters.AddRange(DefaultConstraintWitness.Parameters(declared));
        parameters.AddRange(ConstructorWitnesses.Parameters(ConstructorWitnesses.Of(declared)));
        parameters.AddRange(ContextKeyWitnesses.Parameters(method));
        var located = StructReceivers.ByLocation(method);
        var confined = specialized is null ? [] : UnionSpecialization.OpenedIn(method, specialized.Arguments);
        var target = name + TypeParameters(typeParameters, liftSlots: true, confined);
        GenericEmissionProfile.Method(method, block, target.Contains('<'));
        var arguments = ParameterEmitter.Emit(method.ParametersList, diagnostics, method: method);
        var signature = Parameters([.. parameters, arguments], method.Modifiers.IsStatic, block, receiver, located, isNested);
        var access = Access(MethodEmitter.SignatureTypes(method, declared), method.Modifiers.IsStatic, receiver);
        AttributeEmitter.EmitLines(method.DeclaredAttributesList, writer, diagnostics);
        var constraints = ConfinedParts.Constraints(confined, ConstraintEmitter.Types(blockCopy ?? method.TypeParametersList).Select(TypeNameEmitter.Closed));
        var construction = ConstructionLowering.TracksExtension(method) ? ConstructionLowering.CallParameter : null;
        if(construction is not null)
        {
            writer.WriteLine($"{access}static {returnType} {target}({signature}){constraints}");
            ConstraintEmitter.Emit(typeParameters, writer, liftSlots: true);
            var prefix = method.Modifiers.IsStatic ? "" : $"{(located ? "ref " : "")}{IdentifierSpelling.Of(block.ReceiverParameterName)}, ";
            MethodEmitter.EmitConstructionForwarder(method, target, writer, prefix, parameters);
            writer.WriteBlankLine();
            arguments = ParameterEmitter.Emit(method.ParametersList, diagnostics, method: method, trackConstruction: true);
            signature = Parameters([$"{ConstructionLowering.Runtime()}.Call {construction}", .. parameters, arguments], method.Modifiers.IsStatic, block, receiver, located, isNested);
            access = "internal ";
        }

        writer.WriteLine($"{access}static {asyncModifier}{returnType} {target}({signature}){constraints}");
        ConstraintEmitter.Emit(typeParameters, writer, liftSlots: true);

        using(writer.Block())
        {
            if(method.Body is not null)
            {
                BodyEmitter.EmitMethodBody(method, method.Body, writer, diagnostics,
                    additionalParameterNames: method.Modifiers.IsStatic ? [] : [block.ReceiverParameterName], construction: construction);
            }
        }
    }

    /// <summary>
    /// A property becomes a <c>get_</c> method, because a <c>this</c>-parameter extension has no property
    /// form. The call site is reclassified from an access to an invocation to match.
    /// </summary>
    private static void EmitProperty(
        Property property,
        ExtensionBlock block,
        IMistType receiver,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ref bool first,
        string? copied = null,
        bool isNested = false,
        IReadOnlyList<IMistType>? confined = null)
    {
        AttributeEmitter.RefuseFlags(property.DeclaredAttributesList, diagnostics);
        if(AsyncPromotion.IsPromoted(property.Getter) || AsyncPromotion.IsPromoted(property.Setter))
        {
            AsyncMemberPosition.Refuse(property.DeclarationNode!, "an extension accessor", diagnostics);
            return;
        }

        if(property.Getter is not { } getter)
        {
            return;
        }

        Separate(writer, ref first);

        var typeParameters = copied is null ? block.TypeParametersList : [.. SlotRoutes.ValueRouted(block.TypeParametersList)];
        var genericParameters = TypeParameters(typeParameters, liftSlots: false, confined);
        GenericEmissionProfile.ExtensionProperty(property, block, copied, genericParameters.Length > 0);
        writer.WriteLine(
            $"{Access([property.Type], property.Modifiers.IsStatic, receiver)}static {TypeNameEmitter.Emit(property.Type)} {copied ?? $"get_{property.Name}"}"
            + $"{genericParameters}"
            + $"({Parameters([.. SlotRoutes.HiddenParameters(SlotRoutes.Carried(typeParameters))], property.Modifiers.IsStatic, block, receiver, StructReceivers.ByLocation(property), isNested)}){ConfinedParts.Constraints(confined ?? [], ConstraintEmitter.Types(block.TypeParametersList).Select(TypeNameEmitter.Closed))}");
        ConstraintEmitter.Emit(typeParameters, writer);

        using(writer.Block())
        {
            using var extension = ReceiverSpelling.EnterExtension(block);
            if(getter.Body is { } body)
            {
                BodyEmitter.EmitBlock(body, writer, diagnostics);
            }
            else if(getter.ExpressionBody is { } expression)
            {
                using var lifetimes = LifetimeLowering.Enter(expression, property);
                using var stamps = BodyEmitter.RegisterStamps(expression, writer);
                BodyEmitter.EmitOwnedSequenced(expression, "return ", property.Type, writer, diagnostics);
            }
        }
    }

    /// <summary>
    /// Read off the types the C# signature names and never off the member's own accessibility, since a member
    /// that is not public can still be called from another project; see <see cref="ProgramAnalysis.ExtensionReach"/>.
    /// </summary>
    private static string Access(IEnumerable<IMistType> signature, bool isStatic, IMistType receiver)
    {
        var exposed = isStatic ? signature : signature.Append(receiver);
        var isPublic = exposed.Select(TypeNameEmitter.Closed).All(CarrierVisibility.IsPublic);
        return MemberModifierEmitter.Spell(isPublic ? Accessibility.Public : Accessibility.Internal);
    }

    private static string Parameters(
        IReadOnlyList<string> declared,
        bool isStatic,
        ExtensionBlock block,
        IMistType receiver,
        bool located = false,
        bool isNested = false)
    {
        var parts = declared.Where(part => part.Length > 0).ToList();

        if(!isStatic)
        {
            var isDynamic = SlotBases.Answered(receiver) is { } based ? SlotBases.Spelled(based) == TypeNameEmitter.Dynamic : DynamicOperands.Spells(receiver);
            parts.Insert(0, $"{(isNested || isDynamic ? "" : "this ")}{Receiver(block, receiver, located)}");
        }

        return string.Join(", ", parts);
    }

    private static string Receiver(ExtensionBlock block, IMistType receiver, bool located)
    {
        var spelled = SlotBases.Answered(receiver) is { } based ? SlotBases.Spelled(based) : TypeNameEmitter.Emit(receiver);
        return $"{(located ? "ref " : "")}{spelled} {IdentifierSpelling.Of(block.ReceiverParameterName)}";
    }

    internal static (string Declared, string Forwarded)? Receiver(ExtensionBlock? block, Method method, ClassType? viewed = null)
    {
        var located = StructReceivers.ByLocation(method);
        return method.Modifiers.IsStatic || block?.ResolvedReceiverType is not { } receiver ? null
            : (Receiver(block, viewed is null ? receiver : new ConstructedType(viewed, [.. viewed.TypeParametersList]), located),
                $"{(located ? "ref " : "")}{IdentifierSpelling.Of(block.ReceiverParameterName)}");
    }

    internal static IReadOnlyList<TypeParameter> CarrierTypeParameters(Method method, ExtensionBlock block)
    {
        return UnionSpecialization.BlockCopyParameters(method) ?? [.. block.TypeParametersList, .. method.TypeParametersList];
    }

    private static string TypeParameters(IReadOnlyList<TypeParameter> parameters, bool liftSlots = false, IReadOnlyList<IMistType>? confined = null)
    {
        var carried = parameters.Where(parameter => !SlotRoutes.IsValueRouted(parameter)).Select(DependentCarrierNames.Parameter)
            .Concat(liftSlots ? SlotLift.Synthesized(parameters).Select(SlotLift.Name) : [])
            .Concat(confined?.Select(TypeNameEmitter.Emit) ?? []).ToList();

        return carried.Count == 0 ? "" : $"<{string.Join(", ", carried)}>";
    }

    /// <summary>
    /// What a call writes after the member's name: every closed block supplies its arguments ahead of
    /// the method's own, including when the method declares none, in the order
    /// <see cref="CarrierTypeParameters"/> declares. A projected block merges both lists by their
    /// original CLR ordinals, which need not put the receiver's parameters first.
    /// </summary>
    internal static (IReadOnlyList<IMistType> Arguments, IReadOnlyList<TypeParameter>? Parameters) CallTypeArguments(
        Method? method, IReadOnlyList<IMistType> written)
    {
        if(method is not { ClosedBlock: { } block })
        {
            return method is { DeclaringBlock: { } declaring } && UnionSpecialization.BlockCopyParameters(method) is { } copied
                ? ([.. declaring.TypeParametersList, .. written], copied)
                : (written, method?.TypeParametersList);
        }

        var arguments = block.TypeParametersList.ConvertAll(parameter => method.BlockClosing.Apply(parameter, interner: null));

        if(block.DeclarationNode is null)
        {
            var closing = method.BlockClosing.Extend(TypeSubstitution.ForMethod(method, written));
            var parameters = CarrierTypeParameters(method, block).OrderBy(parameter => parameter.Ordinal).ToList();
            return (parameters.ConvertAll(parameter => closing.Apply(parameter, interner: null)), parameters);
        }

        return ([.. arguments, .. written], CarrierTypeParameters(method, block));
    }

    private static void Separate(CSharpWriter writer, ref bool first)
    {
        if(!first)
        {
            writer.WriteBlankLine();
        }

        first = false;
    }
}