using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The nominal base <see cref="SlotBases"/> gives a declaration: the interface itself, beside the declaration,
/// and each carrier type's answer to its members. An answer is an explicit implementation, so it neither hides
/// nor collides with a base class's own answer, and in an abstract it is the default every implementing type
/// inherits; a type reaching the abstract at more than one closing answers the count for all of them, which also
/// keeps C# from finding two equally specific defaults, and forwards each member through the first of them. A member
/// <see cref="BaseMembers"/> forwards is declared with the declaration's dependent parameters unknown and answered by
/// the member itself; a field is answered by reference, and a struct answers it from the box the interface reaches,
/// since a struct cannot otherwise return its own field.
/// </summary>
internal static partial class SlotBaseEmitter
{
    public static string? Base(MemberType type)
    {
        return Answers(type) ? Implemented(type) : null;
    }

    public static void EmitAnswers(MemberType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var specializing = Specializing();

        foreach(var aggregate in specializing ? [] : SlotBases.Aggregates(type))
        {
            var slots = SlotBases.Getters(aggregate.Abstract).ToList();
            var counted = slots.Count == 0 ? "1" : string.Join(" + ", aggregate.Closings.Select(closing => Fit(slots, closing)));
            writer.WriteLine($"int {SlotBases.Spelled(aggregate.Closings[0])}.{SlotBases.Fits}({Parameters(slots)}) => {counted};");

            foreach(var slot in slots)
            {
                var chosen = Value(slot, aggregate.Closings[^1]);

                for(var i = aggregate.Closings.Count - 2; i >= 0; i--)
                {
                    chosen = $"{Fitting(slots, aggregate.Closings[i])} ? {Value(slot, aggregate.Closings[i])} : {chosen}";
                }

                writer.WriteLine($"{SlotRoutes.Keyword(slot)} {SlotBases.Spelled(aggregate.Closings[0])}.{SlotBases.Getter(slot)}({Parameters(slots)}) => {chosen};");
            }

            var first = aggregate.Closings[0];
            var constrained = type is StructType { IsReadonly: false } ? first : null;
            EmitForwarders(aggregate.Abstract, SlotBases.Spelled(first), $"(({TypeNameEmitter.Emit(first)})this)", writer, diagnostics, constrained);
            anyEmitted = true;
        }

        if(!specializing && type is StructType { IsReadonly: false } structure)
        {
            EmitConstrainedAnswers(structure, writer, diagnostics, ref anyEmitted);
        }

        if(!Answers(type))
        {
            return;
        }

        var implemented = Implemented(type);

        if(type is AbstractType)
        {
            var slots = SlotBases.Getters(type).ToList();
            writer.WriteLine($"int {implemented}.{SlotBases.Fits}({Parameters(slots)}) => {Fit(slots, new ConstructedType(type, type.TypeParametersList))};");

            foreach(var slot in slots)
            {
                writer.WriteLine($"{SlotRoutes.Keyword(slot)} {implemented}.{SlotBases.Getter(slot)}({Parameters(slots)}) => {DependentCarrierNames.ValueRead(slot)};");
            }

            EmitForwarders(type, implemented, receiver: null, writer, diagnostics);
            anyEmitted = true;
            return;
        }

        if(type is StructType)
        {
            writer.WriteLine($"{implemented} {implemented}.{SlotBases.Copy} => this;");
            anyEmitted = true;
        }

        foreach(var ancestor in SlotBases.Sliced(type))
        {
            var sliced = Sliced(ancestor);
            using var inherited = TypeEmitter.Substituting(ancestor.Path);
            writer.WriteLine($"{sliced} {implemented}.{SlotBases.Slicer(ancestor.Definition)} => ({TypeNameEmitter.Emit(ancestor.Reference)})this;");
        }

        if(SlotBases.Forwards(type).Count > 0)
        {
            EmitForwarders(type, implemented, receiver: null, writer, diagnostics);
            anyEmitted = true;
        }

        if(!SlotBases.AnswersGetters(type))
        {
            return;
        }

        foreach(var parameter in SlotBases.Getters(type))
        {
            writer.WriteLine($"{SlotRoutes.Keyword(parameter)} {implemented}.{SlotBases.Getter(parameter)} => {DependentCarrierNames.ValueRead(parameter)};");
            anyEmitted = true;
        }
    }

    public static void EmitDeclaration(MemberType type, string accessibility, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!Emits(type))
        {
            return;
        }

        writer.WriteBlankLine();

        if(ClosingWitnesses.Mark(nested: true) is { } mark)
        {
            writer.WriteLine(mark);
        }

        writer.WriteLine($"{accessibility}interface {SlotBases.Declared(type)}");

        using(writer.Block())
        {
            if(type is AbstractType)
            {
                writer.WriteLine($"int {SlotBases.Fits}({Parameters([.. SlotBases.Getters(type)])});");

                foreach(var slot in SlotBases.Getters(type))
                {
                    writer.WriteLine($"{SlotRoutes.Keyword(slot)} {SlotBases.Getter(slot)}({Parameters([.. SlotBases.Getters(type)])});");
                }
            }

            if(type is StructType)
            {
                writer.WriteLine($"{SlotBases.Declared(type)} {SlotBases.Copy} {{ get; }}");
            }

            foreach(var ancestor in SlotBases.Sliced(type))
            {
                writer.WriteLine($"{Sliced(ancestor)} {SlotBases.Slicer(ancestor.Definition)} {{ get; }}");
            }

            foreach(var forward in SlotBases.Forwards(type))
            {
                if(SlotBases.ConstraintMarker(type, forward.Member) is { } marker)
                {
                    writer.WriteLine($"public readonly struct {marker} {{ }}");
                }

                using(Reading(type, forward.Path))
                {
                    writer.WriteLine(Declared(type, forward, diagnostics));
                    if(Tracked(type, forward) is { } tracked)
                    {
                        writer.WriteLine($"internal {string.Join(" ", [TrackedSignature(tracked, SlotBases.Forwarder(type, tracked), diagnostics), .. MethodEmitter.ConstraintLines(tracked)])};");
                    }

                    if(forward is { ReadInPattern: true, Member: Property property }
                        && SlotBases.ConstraintMarker(type, property) is { } propertyMarker)
                    {
                        writer.WriteLine($"{TypeNameEmitter.Emit(property.Type)} {SlotBases.Forwarder(type, property)} => this[default({propertyMarker})];");
                    }

                    if(forward is { ThroughConstraint: true, MethodGroup: true, Member: Method method } && type is AbstractType)
                    {
                        writer.WriteLine(DeclaredMethodGroup(type, method, diagnostics));
                    }
                }
            }

            foreach(var parameter in type is not AbstractType && SlotBases.AnswersGetters(type) ? SlotBases.Getters(type) : [])
            {
                writer.WriteLine($"{SlotRoutes.Keyword(parameter)} {SlotBases.Getter(parameter)} {{ get; }}");
            }
        }
    }

    public static string Counted(ConstructedType tested, string bound, Func<IMistType, string?> value)
    {
        return $"{bound}.{SlotBases.Fits}({Arguments(tested, value)}) == 1";
    }

    public static string Reading(ConstructedType closing, TypeParameter slot, Func<IMistType, string?> value)
    {
        return $"{SlotBases.Getter(slot)}({Arguments(closing, value)})";
    }

    private static string Arguments(ConstructedType closing, Func<IMistType, string?> value)
    {
        return string.Join(", ", SlotBases.Getters((MemberType)closing.Definition)
            .Select(slot => closing.TypeArguments[slot.Ordinal] is UnknownType or UnknownValueType ? "null" : value(closing.TypeArguments[slot.Ordinal]) ?? "null"));
    }

    private static string Declared(MemberType type, Forwarded forward, DiagnosticBag diagnostics)
    {
        var implemented = SlotBases.Declared(type);
        var name = ForwardedName(type, forward.Member, implemented);
        var marker = MarkerParameter(type, forward.Member, implemented);

        return forward.Member switch
        {
            Field field when name.StartsWith("ǀField_", StringComparison.Ordinal) =>
                $"{TypeNameEmitter.Emit(field.Type)} {name} {{ get;{(BaseMembers.IsWritable(field) ? " set;" : "")} }}",
            Field field => $"ref {(BaseMembers.IsWritable(field) ? "" : "readonly ")}{TypeNameEmitter.Emit(field.Type)} {name} {{ get; }}",
            Property property => $"{TypeNameEmitter.Emit(property.Type)} {name} {{{(property.Getter is null ? "" : " get;")}{(forward.WritesProperty ? " set;" : "")} }}",
            Method method => $"{string.Join(" ", [MethodEmitter.EmitSignature(method, diagnostics, name, leadingParameter: marker), .. MethodEmitter.ConstraintLines(method)])};",
            Indexer indexer => $"{TypeNameEmitter.Emit(indexer.Type)} this[{Prefix(marker)}{ParameterEmitter.Emit(indexer.ParametersList, diagnostics)}] {{{(indexer.Getter is null ? "" : " get;")}{(indexer.Setter is null ? "" : " set;")} }}",
            _ => "",
        };
    }

    private static void EmitForwarders(
        MemberType type, string implemented, string? receiver, CSharpWriter writer, DiagnosticBag diagnostics, ConstructedType? constrained = null)
    {
        foreach(var forward in SlotBases.Forwards(type))
        {
            if(constrained is not null && forward.ThroughConstraint)
            {
                EmitConstrainedAnswer(type, forward, constrained, implemented, writer, diagnostics);
                continue;
            }

            var owner = BaseMembers.DeclaringType(forward.Member);
            var reached = receiver ?? (owner is AbstractType && !ReferenceEquals(owner, type)
                ? $"(({TypeNameEmitter.Emit(BaseMembers.Carried(type, forward.Member, forward.Path))})this)"
                : "this");
            writer.WriteLine(Answered(type, forward, implemented, reached, diagnostics));
            if(Tracked(type, forward) is { } tracked)
            {
                string signature;

                using(Reading(type, forward.Path))
                {
                    signature = TrackedSignature(tracked, $"{implemented}.{SlotBases.Forwarder(type, tracked)}", diagnostics);
                }

                var arguments = AbstractDispatch.DefaultArguments(tracked, spell: parameter =>
                {
                    var spelled = parameter.Modifier.IsRef || LendingConvention.ByLocation(parameter) ? null : $"{Cast(type, forward, parameter.Type)}{IdentifierSpelling.Of(parameter.Name)}";
                    return ConstructionLowering.RefParameter(parameter) is { } state
                        ? $"{spelled ?? MethodEmitter.ForwardArgument(tracked, parameter, null, tracked.ParametersList.IndexOf(parameter))}, ref {state}" : spelled;
                });
                writer.WriteLine($"{signature} => {GenericReadonlyLoan.RefPrefix(tracked)}{reached}.{OverloadNames.Spelled(tracked)}{MethodEmitter.ForwardingTypeArguments(tracked)}({ConstructionLowering.CallParameter}{Tail(arguments)});");
            }
        }
    }

    private static string Answered(MemberType type, Forwarded forward, string implemented, string reached, DiagnosticBag diagnostics)
    {
        var name = $"{implemented}.{ForwardedName(type, forward.Member, implemented)}";
        var marker = MarkerParameter(type, forward.Member, implemented);

        switch(forward.Member)
        {
            case Field field when name.EndsWith($".ǀField_{field.Name}", StringComparison.Ordinal):
                var stored = $"{reached}.{IdentifierSpelling.Of(field.Name)}";
                var written = BaseMembers.IsWritable(field) ? $" set => {stored} = {Cast(type, forward, field.Type)}value;" : "";
                return $"{Read(type, forward, field.Type)} {name} {{ get => {stored};{written} }}";

            case Field field:
                var location = type is StructType && reached == "this"
                    ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {IdentifierSpelling.Of(field.Name)})"
                    : $"{reached}.{IdentifierSpelling.Of(field.Name)}";
                return $"ref {(BaseMembers.IsWritable(field) ? "" : "readonly ")}{Read(type, forward, field.Type)} {name} => ref {location};";

            case Property property:
                var held = $"{reached}.{IdentifierSpelling.Of(property.Name)}";
                var getter = property.Getter is null ? "" : $" get => {held};";
                var setter = forward.WritesProperty ? $" set => {held} = {Cast(type, forward, property.Type)}value;" : "";
                return $"{Read(type, forward, property.Type)} {name} {{{getter}{setter} }}";

            case Method method:
                string signature;

                using(Reading(type, forward.Path))
                {
                    signature = MethodEmitter.EmitSignature(method, diagnostics, name, leadingParameter: marker);
                }

                var call = MethodCall(type, forward, method, reached);
                return reached == "this" && Unfit(type, forward, method) is { } unfit
                    ? $"{signature} {{ {unfit} {(!AsyncPromotion.IsPromoted(method) && OptionalUnion.IsVoid(method.ReturnType) ? "" : "return ")}{call}; }}"
                    : $"{signature} => {GenericReadonlyLoan.RefPrefix(method)}{call};";

            case Indexer indexer:
                string parameters;

                using(Reading(type, forward.Path))
                {
                    parameters = ParameterEmitter.Emit(indexer.ParametersList, diagnostics);
                }

                var index = IndexArguments(type, forward, indexer);
                var get = indexer.Getter is null ? "" : $" get => {reached}[{index}];";
                var set = indexer.Setter is null ? "" : $" set => {reached}[{index}] = {Cast(type, forward, indexer.Type)}value;";
                return $"{Read(type, forward, indexer.Type)} {implemented}.this[{Prefix(marker)}{parameters}] {{{get}{set} }}";

            default:
                return "";
        }
    }

    private static string? Unfit(MemberType type, Forwarded forward, Method method)
    {
        using var carried = TypeNameEmitter.Substituting(BaseMembers.Inner(type, forward.Path));
        return method.ParametersList.Exists(parameter => HeldUnions.IsFilled(parameter.Type)) ? null : ViewedBodies.Unfit(method, method.ParametersList);
    }

    private static string MethodCall(MemberType type, Forwarded forward, Method method, string reached)
    {
        var arguments = AbstractDispatch.DefaultArguments(method, spell: parameter => parameter.Modifier.IsRef || LendingConvention.ByLocation(parameter)
            ? null
            : $"{Cast(type, forward, parameter.Type)}{IdentifierSpelling.Of(parameter.Name)}");
        return $"{reached}.{OverloadNames.Spelled(method)}{MethodEmitter.ForwardingTypeArguments(method)}({arguments})";
    }

    private static string DeclaredMethodGroup(MemberType type, Method method, DiagnosticBag diagnostics)
    {
        var name = SlotBases.Forwarder(type, method);
        var marker = $"{SlotBases.Declared(type)}.{SlotBases.ConstraintMarker(type, method)}";
        var signature = MethodEmitter.EmitSignature(method, diagnostics, name);
        var header = string.Join(" ", [signature, .. MethodEmitter.ConstraintLines(method)]);
        var arguments = AbstractDispatch.DefaultArguments(method);
        var byRef = GenericReadonlyLoan.RefPrefix(method);
        return $"{header} => {byRef}this.{name}{MethodEmitter.ForwardingTypeArguments(method)}(default({marker}){Tail(arguments)});";
    }

    private static string ForwardedName(MemberType type, object member, string implemented)
    {
        return member is Property && MarkerParameter(type, member, implemented) is { } marker
            ? $"this[{marker}]"
            : SlotBases.Forwarder(type, member);
    }

    private static string? MarkerParameter(MemberType type, object member, string implemented)
    {
        return SlotBases.ConstraintMarker(type, member) is { } marker ? $"{implemented}.{marker} ǀslot" : null;
    }

    private static string Prefix(string? parameter)
    {
        return parameter is null ? "" : $"{parameter}, ";
    }

    private static string IndexArguments(MemberType type, Forwarded forward, Indexer indexer)
    {
        var arguments = indexer.ParametersList.Select(parameter => $"{Cast(type, forward, parameter.Type)}{IdentifierSpelling.Of(parameter.Name)}");
        return string.Join(", ", OverloadNames.Marker(indexer) is { } marker ? arguments.Prepend(OverloadNames.MarkerArgument(marker)) : arguments);
    }

    private static string Read(MemberType type, Forwarded forward, IMistType declared)
    {
        using(Reading(type, forward.Path))
        {
            return TypeNameEmitter.Emit(declared);
        }
    }

    private static string Cast(MemberType type, Forwarded forward, IMistType declared)
    {
        var read = Read(type, forward, declared);

        using(TypeNameEmitter.Substituting(BaseMembers.Inner(type, forward.Path)))
        {
            var carried = TypeNameEmitter.Emit(declared);
            return carried == read ? "" : read == TypeNameEmitter.Dynamic ? $"({carried})(object)" : $"({carried})";
        }
    }

    private static Method? Tracked(MemberType type, Forwarded forward)
    {
        return forward.Member is Method method && SlotBases.ConstraintMarker(type, method) is null
            && (ConstructionLowering.TracksCall(method) || ConstructionLowering.TracksAbstractDispatch(method)) ? method : null;
    }

    private static string TrackedSignature(Method method, string name, DiagnosticBag diagnostics)
    {
        return MethodEmitter.EmitSignature(method, diagnostics, name, leadingParameter: $"{ConstructionLowering.Runtime()}.Call {ConstructionLowering.CallParameter}", trackConstruction: true);
    }

    private static Reads Reading(MemberType type, IReadOnlyList<ConstructedType>? path)
    {
        return new Reads(TypeNameEmitter.ReadingBase(SlotBases.Erases(type)), TypeNameEmitter.Substituting(BaseMembers.Unknown(type)), TypeNameEmitter.Substituting(BaseMembers.Inner(type, path)));
    }

    private sealed class Reads(IDisposable reading, IDisposable unknown, IDisposable inner) : IDisposable
    {
        public void Dispose()
        {
            inner.Dispose();
            unknown.Dispose();
            reading.Dispose();
        }
    }

    private static string Parameters(IReadOnlyList<TypeParameter> slots)
    {
        return string.Join(", ", slots.Select(slot => $"{SlotRoutes.Keyword(slot)}? {SlotRoutes.Hidden(slot)}"));
    }

    private static string Fit(IReadOnlyList<TypeParameter> slots, ConstructedType closing)
    {
        return slots.Count == 0 ? "1" : $"({Fitting(slots, closing)} ? 1 : 0)";
    }

    private static string Fitting(IReadOnlyList<TypeParameter> slots, ConstructedType closing)
    {
        return string.Join(" && ", slots.Select(slot => $"({SlotRoutes.Hidden(slot)} is null || {SlotRoutes.Hidden(slot)} == {Value(slot, closing)})"));
    }

    private static string Value(TypeParameter slot, ConstructedType closing)
    {
        return DependentCarrierNames.ValueOf(TypeNameEmitter.Closed(closing.TypeArguments[slot.Ordinal]), slot.Domain!)
            ?? EmissionDiagnostics.Fallback("slot value", $"{TypeDisplay.Mist(closing)}.{slot.Name}", "default");
    }

    private static string Sliced(AbsorbedAncestor ancestor)
    {
        return SlotBases.Slice(ancestor) is { } slice ? TypeNameEmitter.Emit(slice) : "object";
    }

    private static bool Answers(MemberType type)
    {
        return Emits(type) || (Instance(type) is not null && SlotBases.Has(type) && Monomorph.InScope() is null);
    }

    private static string Implemented(MemberType type)
    {
        return Instance(type) is { } instance ? SlotBases.Spelled(instance) : SlotBases.Declared(type);
    }

    private static ConstructedType? Instance(MemberType type)
    {
        return UnionSpecialization.Current() is { } instance && ReferenceEquals(instance.Definition, type) ? instance : null;
    }

    private static bool Emits(MemberType type)
    {
        return SlotBases.Has(type) && !Specializing();
    }

    private static bool Specializing()
    {
        return UnionSpecialization.Current() is not null || Monomorph.InScope() is not null;
    }
}