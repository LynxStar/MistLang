using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownClosingRelay(Method Method, IMistType Closing, string Name);

internal sealed record SignatureErasure(IReadOnlyDictionary<Parameter, string> Parameters, string? Returned)
{
    public IReadOnlyCollection<string> Hidden { get; init; } = [];
}

/// <summary>
/// A call that selects one of several closings of a default casts the receiver to that closing. A closing that
/// holds <c>unknown</c> has no C# type the object converts to, so on a receiver spelled <c>dynamic</c> the call
/// names a relay instead, and the cast is made inside the class, where the closing is spelled in the
/// class's own parameters. The relay implements no slot, so it cannot dispatch back into itself. Only a relay the
/// program calls is written. The runtime binder applies C#'s accessibility at the call, so a relay is never narrower
/// than <c>internal</c>, and <c>object</c> stands in its signature for a private or protected type.
/// </summary>
internal static class UnknownClosingRelays
{
    [ThreadStatic]
    private static HashSet<string>? called;

    public static IDisposable Enter(ProgramModelClass model)
    {
        var enclosing = called;
        var (bodies, adopters) = (new List<object>(), new Dictionary<object, ClassType>(ReferenceEqualityComparer.Instance));
        foreach(var root in EmittedSources.Bodies(model))
        {
            var first = bodies.Count;
            bodies.AddRange(BodyWalker.DescendantsAndSelf(root.Root));
            for(var i = first; root.Owner is ClassType adopter && i < bodies.Count; i++)
            {
                if(bodies[i] is InvocationExpression { Receiver: MethodReferenceExpression, Method: { DeclaringType: AbstractType, TypeParametersList.Count: > 0 } })
                {
                    adopters.Add(bodies[i], adopter);
                }
            }
        }

        var viewing = model.TypeInterner.ConstructedTypes.Any(UnknownViewPlaces.HoldsUnknown) ? bodies : [];
        var places = UnknownPlaceRelays.Enter(viewing);
        var nodes = bodies
            .Where(node => node is InvocationExpression or FunctionReferenceExpression or IndexExpression or MemberAccessExpression or AssignmentExpression
                or ExtensionPropertyAccessExpression).ToList();
        var classes = model.TypesByFQN.Values.OfType<ClassType>().Where(type => type is { OwesDeclarations: false, BaseType: not null }).ToList();
        called = nodes.Select(Called).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return new CalledScope(enclosing, [UnknownLocationRelays.Enter(nodes, adopters, classes), UnknownAccessorRelays.Enter(nodes), HandedTuples.Enter(nodes), ViewConversions.Enter(viewing, model.TypeInterner.ConstructedTypes), places]);
    }

    private static string? Called(object node)
    {
        return node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression access, DefaultClosing: { } closing } call => Name(access.Receiver.Type, call.Method, closing),
            FunctionReferenceExpression { Receiver: { } receiver, DefaultClosing: { } closing } group => Name(receiver.Type, group.Method, closing),
            _ => null,
        };
    }

    public static List<UnknownClosingRelay> Of(ClassType type)
    {
        var relays = new List<UnknownClosingRelay>();
        var reached = QualifiedAnswers.Reached(type).ToList();

        if(!reached.Exists(each => TypeParameterOccurrences.In(each.Closing).Any()))
        {
            return relays;
        }

        var names = reached.SelectMany(each => each.Abstract.MethodsList)
            .Where(method => method is { Body: not null, Modifiers.IsStatic: false } && !AbstractDispatch.Dispatched(method))
            .Select(method => method.Name).Distinct(StringComparer.Ordinal);
        var identity = Convert.ToHexStringLower(Encoding.UTF8.GetBytes(type.FullyQualifiedName));

        foreach(var name in names)
        {
            if(TypeMemberLookup.Find(type, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null)) is not MethodGroupResult group)
            {
                continue;
            }

            foreach(var candidate in group.Methods)
            {
                if(candidate is { DefaultDeclaration: { } declaration, DefaultClosing: { } closing }
                    && !AbstractDispatch.Dispatched(declaration) && TypeParameterOccurrences.In(closing).Any())
                {
                    relays.Add(new UnknownClosingRelay(declaration, closing, IdentifierSpelling.Generated($"__{name}_closing", $"{identity}_{relays.Count}")));
                }
            }
        }

        return relays;
    }

    public static string? Name(IMistType? receiver, object? selected, IMistType closing)
    {
        return Selected(receiver, selected, closing)?.Name;
    }

    public static UnknownClosingRelay? Selected(IMistType? receiver, object? selected, IMistType closing)
    {
        if(receiver is null || !TypeParameterOccurrences.BearsUnknown(closing)
            || DefaultSlots.ConcreteReceiver(receiver) is not ConstructedType { Definition: ClassType type } construction
            || !UnknownViews.IsClosedWithUnknown(construction))
        {
            return null;
        }

        var substitution = TypeSubstitution.ForReceiver(construction);
        return Of(type).Find(relay => ReferenceEquals(relay.Method, selected)
            && ContextKeys.Same(substitution.Apply(relay.Closing, interner: null), closing));
    }

    public static void Emit(ClassType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        if(called is not { Count: > 0 } names)
        {
            return;
        }

        foreach(var (method, closing, name) in Of(type).Where(relay => names.Contains(relay.Name)))
        {
            EmitCopies(method, closing, type, name, [], UnknownReturn.Declared, writer, diagnostics, ref anyEmitted);
        }
    }

    internal static void EmitCopies(
        Method method, IMistType? closing, ClassType type, string name, IReadOnlyList<LentParameter> lent, UnknownReturn returned,
        CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, IReadOnlyList<TypeParameter>? stated = null)
    {
        var target = closing is null ? "this" : $"(({TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing)})this)";
        var restated = lent.Count > 0 && closing is ConstructedType { TypeArguments: var written }
            && written.Any(argument => TypeNameEmitter.Emit(argument) != TypeNameEmitter.EmitNominal(argument));
        using var writing = closing is null ? null : DependentCarrierNames.WritingInto(type);
        using var closed = stated is not null && closing is not null ? Closed(type, closing)
            : closing is ConstructedType constructed ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(constructed)) : null;

        foreach(var arguments in UnionSpecialization.RestatedCopies(method, type))
        {
            using var copy = TypeEmitter.Copying(method, answer: null, arguments);
            var member = arguments is null ? OverloadNames.Spelled(method) : UnionSpecialization.Name(method, arguments);
            var called = restated
                ? $"(({TypeNameEmitter.Dynamic})this).{AbstractDispatch.RestatedCallName(method, type) ?? DefaultMemberDuplication.ClosingCallName(method, type) ?? member}"
                : $"{target}.{member}";
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            EmitRelay(method, UnionSpecialization.Copied(name, arguments), called, lent, returned, writer, diagnostics, stated);
            if(ConstructionLowering.TracksCall(method))
            {
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                EmitRelay(method, UnionSpecialization.Copied(name, arguments), called, lent, returned, writer, diagnostics, construction: ConstructionLowering.CallParameter);
            }
        }
    }

    internal static void EmitInferred(UnknownLocationRelay relay, IReadOnlyList<TypeParameter> stated, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var method = relay.Method;
        var target = relay.Block is not null ? $"{(relay.ExtendsOwner ? $"{ExtensionCalls.Carrier(method)}." : "")}{OverloadNames.Spelled(method)}"
            : method.DeclaringType is AbstractType ? Default(relay) : $"{(method.Modifiers.IsStatic ? "" : "this.")}{OverloadNames.Spelled(method)}";
        using var writing = relay.ExtendsOwner || relay.Closing is not null ? DependentCarrierNames.WritingInto(relay.Owner!) : null;
        using var renamed = relay.ExtendsOwner || relay.Behind is null ? null : DependentCarrierNames.RenamingParameters(relay.Behind.Definition.TypeParametersList.ToDictionary(
            parameter => parameter, parameter => IdentifierSpelling.Generated("__viewed", parameter.Name)));
        using var closed = relay.Closing is { } closing ? Closed(relay.Owner!, closing) : relay.Behind is { } behind ? TypeNameEmitter.Substituting(behind.Closing) : null;
        EmitRelay(method, relay.Name, target, relay.Lent, relay.Returned, writer, diagnostics, stated, inferred: relay);
    }

    private static IDisposable Closed(ConcreteType owner, IMistType closing)
    {
        return TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing as ConstructedType)
            .Extend(TypeSlots.Closing(owner, AbstractInheritance.Reached([closing], interner: null).Select(each => each.Definition))));
    }

    private static string Default(UnknownLocationRelay relay)
    {
        var (method, owner, selected) = (relay.Method, relay.Owner!, relay.IsSelected ? relay.Closing : null);
        var through = QualifiedCall.ThroughSelectedDefault(owner, method, selected)
            ?? (selected is null ? QualifiedCall.Through(owner, method) ?? HiddenBaseCall.ReceiverType(owner, method) ?? NativeDefaultCall.ReceiverType(owner, method) : null);
        var member = through is not null ? null
            : QualifiedCall.Name(owner, method, selected) ?? AbstractDispatch.RestatedCallName(method, owner) ?? DefaultMemberDuplication.ClosingCallName(method, owner);
        return $"{(through is null ? "this" : $"(({TypeNameEmitter.Emit(through)})this)")}.{member ?? OverloadNames.Spelled(method)}";
    }

    private static void EmitRelay(
        Method method, string name, string target, IReadOnlyList<LentParameter> entering, UnknownReturn returned, CSharpWriter writer, DiagnosticBag diagnostics,
        IReadOnlyList<TypeParameter>? stated = null, string? construction = null, UnknownLocationRelay? inferred = null)
    {
        var (block, isOwned) = (inferred?.Block, inferred?.ExtendsOwner == true);
        var extended = isOwned ? null : ExtensionBlockEmitter.Receiver(block, method, inferred?.Behind?.Definition);
        var access = block is not null ? Accessibility.Internal : stated is not null && method.DeclaringType is not AbstractType ? method.Modifiers.Accessibility
            : construction is null && MethodEmitter.ClosedSignatureAccessibility(method) == Accessibility.Public ? Accessibility.Public : Accessibility.Internal;
        var lent = entering.ToDictionary(each => each.Parameter);
        var restricted = method.ParametersList.FindAll(parameter => stated is null
            && !lent.ContainsKey(parameter) && !parameter.IsFlattened && !LendingConvention.PassesLocation(parameter) && Restricted(parameter.Type));
        var unfit = restricted.Count == 0 && construction is null && inferred is null or { Behind: null, ExtendsOwner: false }
            ? ViewedBodies.Unfit(method, entering.Where(each => UnknownEntries.IsObject(each.Viewed)).Select(each => each.Parameter)) : null;
        var reference = returned == UnknownReturn.Declared ? GenericReadonlyLoan.RefPrefix(method) : "";
        var erasure = new SignatureErasure(restricted.Concat(entering.Select(each => each.Parameter)).ToDictionary(parameter => parameter, parameter =>
                lent.TryGetValue(parameter, out var each) && IsTyped(each, method) ? TypeNameEmitter.Emit(each.Viewed) : "object"),
            Returned: returned != UnknownReturn.Declared || (unfit is not null && TypeParameterOccurrences.In(method.ReturnType).Any()) || (stated is null && reference.Length == 0 && !method.Modifiers.IsRef && Restricted(method.ReturnType)) ? "object" : null)
        {
            Hidden = [.. inferred?.Opened.Select(SlotRoutes.Hidden) ?? []],
        };
        var enclosing = isOwned ? [] : inferred?.Behind?.Definition.TypeParametersList ?? block?.TypeParametersList ?? [];
        var leading = construction is not null ? $"{ConstructionLowering.Runtime()}.Call {construction}"
            : string.Join(", ", SlotRoutes.Carried([.. (block?.TypeParametersList ?? []).Where(parameter => !inferred!.Opened.Contains(parameter))])
                .Select(parameter => $"{(parameter.IsDependent ? SlotRoutes.Keyword(parameter) : ClosingWitnesses.Of(TypeNameEmitter.Emit(parameter)))} {SlotRoutes.Hidden(parameter)}")
                .Prepend(extended?.Declared).Prepend(UnknownLocationRelays.StatedParameters(stated ?? [])).OfType<string>());
        var signature = MethodEmitter.EmitSignature(method, diagnostics, name, leadingParameter: leading.Length == 0 ? null : leading, trackConstruction: construction is not null,
            leadingTypeParameter: enclosing.Count == 0 ? null : string.Join(", ", enclosing.Select(TypeNameEmitter.Emit)), erasure: erasure);
        var constraints = string.Concat(ConstraintEmitter.Lines(enclosing, liftSlots: true).Concat(MethodEmitter.ConstraintLines(method)).Select(line => $" {line}"));
        var bindsHere = BodyEmitter.BindsAtCompileTime(method.ParametersList, method);
        var forwarded = MethodEmitter.ForwardingArguments(method, hides: inferred is null, spell: parameter =>
        {
            var spelled = lent.TryGetValue(parameter, out var entered) ? Lend(entered, method)
                : restricted.Contains(parameter) ? $"({TypeNameEmitter.Emit(parameter.Type)}){IdentifierSpelling.Of(parameter.Name)}"
                : bindsHere && DynamicOperands.Spells(parameter.Type) ? DynamicOperands.Forwarded(parameter, method) : null;
            return construction is not null && ConstructionLowering.RefParameter(parameter) is { } state
                ? $"{spelled ?? MethodEmitter.ForwardArgument(method, parameter, null, method.ParametersList.IndexOf(parameter))}, ref {state}" : spelled;
        });
        forwarded = inferred is not null ? string.Join(", ", UnknownLocationRelays.Hidden(inferred).Prepend(isOwned ? "this" : extended?.Forwarded).Append(forwarded).Where(part => part is { Length: > 0 }))
            : construction is null ? forwarded : $"{construction}, {forwarded}";
        var asynchronous = AsyncPromotion.EmitsAsync(method) && entering.Any(each => each.Parameter.Modifier.IsRef);
        var located = entering.Select(each => each.Parameter).Where(parameter => parameter.Modifier.IsRef && (asynchronous || !BorrowedCarrier.IsReadonly(parameter))).ToList();
        var copied = entering.Where(each => !asynchronous && BorrowedCarrier.IsReadonly(each.Parameter) && IsConverted(each)).ToList();
        var declaration = $"{MemberModifierEmitter.Spell(access)}{(method.Modifiers.IsStatic || (block is not null && !isOwned) ? "static " : "")}{(asynchronous ? "async " : "")}{signature}{constraints}";
        var closed = block is not { TypeParametersList.Count: > 0 } ? MethodEmitter.ForwardingTypeArguments(method) : $"<{string.Join(", ", block.TypeParametersList.Concat(method.TypeParametersList).Select(TypeNameEmitter.Emit))}>";
        var member = $"{target}{closed}({forwarded}){(GenericReadonlyLoan.ReturnsLoan(method) ? ".Value" : "")}";
        var call = $"{reference}{UnknownReturns.Answer(returned, method.ReturnType, member)};";
        if(located.Count == 0 && copied.Count == 0)
        {
            if(unfit is not null)
            {
                writer.WriteLine(declaration);
                using var body = writer.Block();
                writer.WriteLine(unfit);
                writer.WriteLine($"{(!AsyncPromotion.IsPromoted(method) && OptionalUnion.IsVoid(method.ReturnType) ? "" : "return ")}{call}");
                return;
            }

            writer.WriteLine($"{declaration} => {call}");
            return;
        }

        var unchanged = $"{TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.Equals";
        var result = asynchronous && !AsyncPromotion.IsPromoted(method) ? TaskResult.Of(method.ReturnType) ?? method.ReturnType : method.ReturnType;
        var completing = $"{(OptionalUnion.IsVoid(result) ? "" : "return ")}{(asynchronous ? "await " : "")}{call}";
        writer.WriteLine(declaration);
        using(writer.Block())
        {
            foreach(var each in copied)
            {
                writer.WriteLine($"var {Held(each.Parameter)} = {UnknownEntries.Enter(IdentifierSpelling.Of(each.Parameter.Name), each.Viewed, each.Parameter.Type)};");
            }

            if(located.Count == 0)
            {
                writer.WriteLine(completing);
                return;
            }

            foreach(var parameter in located)
            {
                writer.WriteLine($"var {Held(parameter)} = {(asynchronous ? HeldCell(parameter) : UnknownEntries.Cast(IdentifierSpelling.Of(parameter.Name), parameter.Type))};");
                writer.WriteLine($"object {Entered(parameter)} = {HeldValue(parameter, asynchronous)};");
            }

            writer.WriteLine("try");
            using(writer.Block())
            {
                writer.WriteLine(completing);
            }

            writer.WriteLine("finally");
            using(writer.Block())
            {
                foreach(var parameter in located)
                {
                    var (location, value) = (IdentifierSpelling.Of(parameter.Name), HeldValue(parameter, asynchronous));
                    var stored = HeldUnions.IsFilled(parameter.Type) ? $"{TypeNames.Of(HeldUnions.Runtime)}.Held({value})" : value;
                    var separate = asynchronous ? $"!ReferenceEquals({Held(parameter)}, {location}) && " : "";
                    writer.WriteLine($"if ({separate}!{unchanged}({Entered(parameter)}, {value})) {{ {location}{(asynchronous ? ".Value" : "")} = {stored}; }}");
                }
            }
        }
    }

    private static string Lend(LentParameter lent, Method method)
    {
        var parameter = lent.Parameter;
        if(!parameter.Modifier.IsRef)
        {
            var value = IdentifierSpelling.Of(parameter.Name);
            return lent.IsCollected ? UnknownEntries.Collect(value, lent.Viewed, parameter.Type)
                : parameter.IsFlattened ? UnknownEntries.EnterWhole(value, lent.Viewed, parameter.Type) : UnknownEntries.Enter(value, lent.Viewed, parameter.Type);
        }

        if(AsyncPromotion.EmitsAsync(method))
        {
            return Held(parameter);
        }

        var (name, access) = (IdentifierSpelling.Of(parameter.Name), TypeNames.Of("System.Runtime.CompilerServices.Unsafe"));
        var isReadonly = BorrowedCarrier.IsReadonly(parameter);
        var location = !UnknownEntries.IsObject(lent.Viewed) ? IsConverted(lent) ? Held(parameter) : name
            : $"({IsObject(parameter)} ? ref {access}.As<object, {TypeNameEmitter.Emit(parameter.Type)}>(ref {(isReadonly ? $"{access}.AsRef(in {name})" : name)}) : ref {Held(parameter)})";
        return !isReadonly ? $"ref {location}"
            : !BorrowedCarrier.PassesLoan(parameter, method) ? $"in {location}"
            : $"new {(GenericReadonlyLoan.Applies(parameter, method) ? GenericReadonlyLoan.Type(parameter.Type) : BorrowedCarrier.Type(parameter.Type, readOnly: true))}(in {location})";
    }

    private static bool IsConverted(LentParameter lent)
    {
        return UnknownEntries.IsObject(lent.Viewed) || UnknownEntries.HasParts(lent.Viewed, lent.Parameter.Type);
    }

    private static bool IsTyped(LentParameter lent, Method method)
    {
        return BorrowedCarrier.IsReadonly(lent.Parameter) && !AsyncPromotion.EmitsAsync(method) && !UnknownEntries.IsObject(lent.Viewed);
    }

    private static string HeldCell(Parameter parameter)
    {
        var (cell, location) = (AsyncLentLocations.CellType(TypeNameEmitter.Emit(parameter.Type)), IdentifierSpelling.Of(parameter.Name));
        return $"{IsObject(parameter)} ? ({cell})(object){location} : new {cell}({UnknownEntries.Cast($"{location}.Value", parameter.Type)})";
    }

    private static string IsObject(Parameter parameter)
    {
        var type = TypeNameEmitter.EmitUnannotated(parameter.Type);
        return $"typeof({(type == TypeNameEmitter.Dynamic ? "object" : type)}) == typeof(object)";
    }

    private static string HeldValue(Parameter parameter, bool asynchronous)
    {
        return asynchronous ? $"{Held(parameter)}.Value" : Held(parameter);
    }

    private static string Held(Parameter parameter)
    {
        return IdentifierSpelling.Generated("__held", parameter.Name);
    }

    private static string Entered(Parameter parameter)
    {
        return IdentifierSpelling.Generated("__entered", parameter.Name);
    }

    internal static bool Restricted(IMistType exposed)
    {
        return Declarations.Effective(TypeNameEmitter.Closed(exposed)) is not (Accessibility.Public or Accessibility.Internal);
    }

    private sealed class CalledScope(HashSet<string>? enclosing, IReadOnlyList<IDisposable> relays) : IDisposable
    {
        public void Dispose()
        {
            foreach(var each in relays)
            {
                each.Dispose();
            }

            called = enclosing;
        }
    }
}