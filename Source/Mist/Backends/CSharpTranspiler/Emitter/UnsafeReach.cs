using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The members a body reaches that C# refuses from where the body is written. A conversion running a
/// <c>Clone</c> body is declared on the newtype, while the body is its source's own code and reaches the
/// private members of either type (newtypes spec Requirement 10.2), so each member C# would refuse there is
/// called through an UnsafeAccessor declared beside the conversion, or where <see cref="AccessorHolder"/> places
/// a generic definition's. A member a derived struct absorbs is likewise its ancestor's own code in another C# type
/// (struct-inheritance Requirement 3.4). Nothing the program's own code may touch is widened, and a member C# already admits
/// is written as it always is.
/// </summary>
internal sealed partial class UnsafeReach : IDisposable
{
    [ThreadStatic]
    private static UnsafeReach? current;

    [ThreadStatic]
    private static UnsafeReach? absorber;

    private readonly ConcreteType home;
    private readonly IMistType receiver;
    private readonly IMistType result;
    private readonly UnsafeAccessors accessors;
    private readonly MemberType? relocatedTo;
    private readonly bool absorbs;
    private readonly bool isApart;
    private readonly UnsafeReach? previous;
    private int initializers;
    private Expression? stored;

    private UnsafeReach(
        ConcreteType home, IMistType receiver, IMistType result, string prefix, DiagnosticBag diagnostics, MemberType? relocatedTo = null, bool absorbs = false, bool isApart = false)
    {
        this.home = home;
        this.receiver = receiver;
        this.result = result;
        this.relocatedTo = relocatedTo;
        this.absorbs = absorbs;
        this.isApart = isApart;
        accessors = new UnsafeAccessors(home, prefix, diagnostics, spellsOpen: absorbs);
        previous = current;
    }

    public IReadOnlyList<IReadOnlyList<string>> Declarations => accessors.Declarations;

    public static UnsafeReach Enter(ConcreteType home, CastOperator conversion, string prefix, DiagnosticBag diagnostics)
    {
        current = new UnsafeReach(home, conversion.SourceParameter.Type, conversion.TargetType, prefix, diagnostics);
        return current;
    }

    public static UnsafeReach Enter(ConcreteType home, ConstructedType instance, MemberType relocatedTo, DiagnosticBag diagnostics)
    {
        current = new UnsafeReach(home, instance, instance, "NestedUnion", diagnostics, relocatedTo);
        return current;
    }

    public void Emit(CSharpWriter writer)
    {
        foreach(var declaration in Declarations)
        {
            writer.WriteBlankLine();
            foreach(var line in declaration)
            {
                writer.WriteLine(line);
            }
        }

        foreach(var holder in accessors.Holders)
        {
            holder.Place(home, writer);
        }
    }

    public void Dispose()
    {
        current = previous;
    }

    public static IMistType Closed(MemberType declaring)
    {
        return current is { } reach ? ClosedOwner(declaring, reach.receiver, reach.result) : declaring;
    }

    public static string? Implicit(FieldReferenceExpression reference)
    {
        var field = reference.Field;
        return current is { } reach && !reach.Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, reach.receiver)
            ? $"{reach.accessors.Field(field, Owner(field.DeclaringType!, field.Modifiers.IsStatic, reach.receiver, reach.result), BodyEmitter.NeedsWritableTemporary(reference))}({Leading(field.DeclaringType, field.Modifiers.IsStatic, null)})"
            : null;
    }

    public static IDisposable? Storing(Expression target)
    {
        return current is { } reach ? new StoreScope(reach, target) : null;
    }

    public static string? Implicit(PropertyReferenceExpression reference)
    {
        var property = reference.Property;
        return current is { } reach && !reach.Reaches(reach.Used(property, reference), property.Modifiers.IsStatic, property.DeclaringType, reach.receiver)
            ? reach.Reached(reference, property, Owner(property.DeclaringType!, property.Modifiers.IsStatic, reach.receiver, reach.result), Leading(property.DeclaringType, property.Modifiers.IsStatic, null))
            : null;
    }

    public static string? Access(MemberAccessExpression access, Func<string> renderReceiver)
    {
        if(current is not { } reach)
        {
            return null;
        }

        var present = Present(access.Node);
        var target = access.IsConditional ? () => present
            : access.Member is PropertyResult { Property: var read } && !IsAuto(read) ? () => Receiver(access.Receiver, read.DeclaringType, _ => renderReceiver())
            : renderReceiver;

        var reached = access.Member switch
        {
            FieldResult { Field: var field }
                when !reach.Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, reach.Held(access.Receiver))
                => $"{reach.accessors.Field(field, Owner(field.DeclaringType!, field.Modifiers.IsStatic, access.Receiver.Type), BodyEmitter.NeedsWritableTemporary(access))}({Leading(field.DeclaringType, field.Modifiers.IsStatic, target)})",
            PropertyResult { Property: var property }
                when !reach.Reaches(reach.Used(property, access), property.Modifiers.IsStatic, property.DeclaringType, reach.Held(access.Receiver))
                => reach.Reached(access, property, Owner(property.DeclaringType!, property.Modifiers.IsStatic, access.Receiver.Type), Leading(property.DeclaringType, property.Modifiers.IsStatic, target)),
            _ => null,
        };

        return reached is not null && access.IsConditional
            ? $"({renderReceiver()} is {{ }} {present} ? ({TypeNameEmitter.Emit(access.Type)}){reached} : null)"
            : reached;
    }

    public static (string Open, string Close)? Call(InvocationExpression invocation, Func<Expression, string> render)
    {
        if(Reaching(invocation) is not { } reach || invocation.Method is not { } method)
        {
            return null;
        }

        var (receiverType, explicitReceiver, typeArguments) = invocation.Receiver switch
        {
            MethodReferenceExpression reference => (reach.receiver, null, reference.TypeArguments),
            MemberAccessExpression access => (reach.Held(access.Receiver), access, access.TypeArguments),
            _ => (null, null, []),
        };

        if(receiverType is null || (explicitReceiver is null && reach.Copies(method)) || reach.Reaches(method, receiverType))
        {
            return null;
        }

        var witnesses = PassesWitnesses(invocation);
        var accessor = reach.accessors.Method(method, Owner(method.DeclaringType!, method.Modifiers.IsStatic, receiverType, reach.result), witnessed: witnesses)
            + (typeArguments.Count == 0 ? "" : $"<{string.Join(", ", typeArguments.Select(TypeNameEmitter.Emit))}>");
        var separator = invocation.Arguments.Count > 0 && !witnesses ? ", " : "";

        if(explicitReceiver is not { IsConditional: true })
        {
            var leading = Leading(method.DeclaringType, method.Modifiers.IsStatic, explicitReceiver is null ? null : () => Receiver(explicitReceiver.Receiver, method.DeclaringType, render));
            return ($"{accessor}({leading}{separator}", ")");
        }

        var present = Present(invocation.Node);

        if(OptionalUnion.IsVoid(method.ReturnType))
        {
            var target = method.DeclaringType is StructType ? $"{present}.GetValueOrDefault()" : present;
            return ($"{reach.When()}({render(explicitReceiver.Receiver)}, {present} => {accessor}({target}{separator}", "))");
        }

        return ($"({render(explicitReceiver.Receiver)} is {{ }} {present} ? ({TypeNameEmitter.Emit(invocation.Type)}){accessor}({present}{separator}", ") : null)");
    }

    public static string? Construction(NewExpression creation)
    {
        if(current is not { } reach
            || creation.Constructor is not { DeclaringType: ConcreteType owner } constructor
            || reach.Reaches(constructor.Modifiers.Accessibility, isStatic: true, owner, null))
        {
            return null;
        }

        return reach.accessors.Constructor(constructor, owner, creation.Type);
    }

    public static Entries? Initializer(NewExpression creation, bool awaits)
    {
        if(current is not { } reach
            || Definition(creation.Type) is not MemberType created
            || !creation.Initializer.Any(entry => entry.Member is { } member
                && ConstructorInitializers.TrackedSetter(entry) is null && !reach.Reaches(member, created)))
        {
            return null;
        }

        var target = $"__initialized{reach.initializers++}";

        if(awaits)
        {
            return reach.WrittenLater(creation, target);
        }

        if(reach.absorbs && creation.Initializer.All(entry => entry.MemberName is not null && ReadonlySetters.InitializedBy(creation, entry) is null))
        {
            return new Entries($"{reach.Built()}(", target, $" is var {target}", entry => $" && ({entry.TrimEnd(';')}) is var _", $", {target})");
        }

        if(created is StructType)
        {
            return new Entries($"{reach.Bound()}(", target, $", {target} => {{ ", entry => $"{entry} ", $"return {target}; }})");
        }

        var helper = reach.accessors.Helper("Initialized", name =>
        [
            $"private static __T {name}<__T>(__T target, {TypeNames.Of("System.Action")}<__T> initialize)",
            "{",
            "    initialize(target);",
            "    return target;",
            "}",
        ]);

        return new Entries($"{helper}(", target, $", {target} => {{ ", entry => $"{entry} ", "})");
    }

    public static string InitializerEntry(NewExpression creation, ObjectInitializerAssignment entry, string target, string value)
    {
        if(ConstructorInitializers.TrackedSetter(entry) is { } setter)
        {
            return $"{target}.{setter} = {value};";
        }

        if(entry.MemberName is not { } name)
        {
            return $"{HiddenBaseCall.AddTarget(creation, entry, target)}.Add({value});";
        }

        var assignment = $"{target}.{IdentifierSpelling.Of(name)} = {value};";
        if(current is not { } reach || Definition(creation.Type) is not MemberType created)
        {
            return assignment;
        }

        return entry.Member switch
        {
            FieldResult { Field: var field } when !reach.Reaches(field.Modifiers.Accessibility, false, field.DeclaringType, created)
                => $"{reach.accessors.Field(field, Owner(field.DeclaringType!, field.Modifiers.IsStatic, creation.Type))}({target}) = {value};",
            PropertyResult { Property: var property } when !reach.Reaches(reach.Used(property, reads: false, writes: true), false, property.DeclaringType, created)
                => reach.Write(property, Owner(property.DeclaringType!, property.Modifiers.IsStatic, creation.Type), target, entry.TargetType ?? property.Type, value) + ";",
            _ => assignment,
        };
    }

    public static string? Assignment(AssignmentExpression assignment, Func<Expression, string> render, Func<Replay> replay, bool discarded)
    {
        if(Reaching(assignment.Target) is not { } reach)
        {
            return null;
        }

        if(assignment.Target is IndexExpression { Indexer: { Modifiers.IsRef: false } indexer } index
            && !reach.Reaches(reach.Used(indexer, reads: assignment.IsCoalescing, writes: true), false, indexer.DeclaringType, reach.Held(index.Receiver)))
        {
            var owner = ClosedOwner(indexer.DeclaringType!, index.Receiver.Type, reach.result);
            var set = reach.accessors.Indexer(indexer, owner, isSetter: true);

            if(reach.absorbs || (reach.hides && assignment.IsCoalescing))
            {
                return reach.Stored(assignment, replay(), target => $"{reach.accessors.Indexer(indexer, owner, isSetter: false)}({target})", $"{set}(__t, __k, __v)", render(assignment.Value));
            }

            if(!assignment.IsCoalescing)
            {
                return discarded
                    ? $"{set}({render(index.Receiver)}, {render(index.Index)}, {render(assignment.Value)})"
                    : reach.Assigned(indexer.DeclaringType is StructType, render(index.Receiver), render(index.Index), $"{set}(__t, __k, __v)", Stored(assignment, render));
            }

            var get = reach.accessors.Indexer(indexer, owner, isSetter: false);

            return reach.Coalesced(indexer.DeclaringType is StructType, render(index.Receiver), render(index.Index), $"{get}(__t, __k)", $"{set}(__t, __k, __v)", render(assignment.Value));
        }

        var (property, receiverType, renderReceiver) = WrittenStatic.Of(assignment.Target) switch
        {
            PropertyReferenceExpression implicitProperty => (implicitProperty.Property, reach.receiver, (Func<string>?)null),
            MemberAccessExpression { Member: PropertyResult found, IsConditional: false } access
                => (found.Property, reach.Held(access.Receiver), () => render(access.Receiver)),
            _ => (null, null, null),
        };

        if(property is null || IsAuto(property) || reach.Reaches(reach.Used(property, reads: assignment.IsCoalescing, writes: true), property.Modifiers.IsStatic, property.DeclaringType, receiverType))
        {
            return null;
        }

        var propertyOwner = Owner(property.DeclaringType!, property.Modifiers.IsStatic, receiverType!, reach.result);
        var setter = reach.accessors.Property(property, propertyOwner, isSetter: true);

        if(reach.absorbs)
        {
            var at = property.Modifiers.IsStatic ? new Replay(NoTarget(propertyOwner), NoTarget(propertyOwner), null) : replay();
            return reach.Stored(assignment, at, holder => $"{reach.accessors.Property(property, propertyOwner, isSetter: false)}({holder})", $"{setter}(__t, __v)", render(assignment.Value));
        }

        var target = Leading(property.DeclaringType, property.Modifiers.IsStatic, renderReceiver);

        if(!assignment.IsCoalescing && discarded)
        {
            return $"{setter}({target}, {render(assignment.Value)})";
        }

        var typedTarget = property.Modifiers.IsStatic ? NoTarget(propertyOwner) : target;

        if(!assignment.IsCoalescing)
        {
            return reach.Assigned(InPlace(property), typedTarget, "(object?)null", $"{setter}(__t, __v)", Stored(assignment, render));
        }

        var getter = reach.accessors.Property(property, propertyOwner, isSetter: false);

        return reach.Coalesced(InPlace(property), typedTarget, "(object?)null", $"{getter}(__t)", $"{setter}(__t, __v)", render(assignment.Value));
    }

    public static string? Compound(CompoundAssignmentExpression compound, Func<Expression, string> render, Func<string, string> operate, Func<Replay> replay)
    {
        if(Reaching(compound.Target) is not { } reach)
        {
            return null;
        }

        var postfix = compound.IncrementForm == IncrementForm.Postfix ? "true" : "false";

        if(compound.Target is IndexExpression { Indexer: { Modifiers.IsRef: false } indexer } index
            && !reach.Reaches(Narrowest(indexer), false, indexer.DeclaringType, reach.Held(index.Receiver)))
        {
            var owner = ClosedOwner(indexer.DeclaringType!, index.Receiver.Type, reach.result);
            var get = reach.accessors.Indexer(indexer, owner, isSetter: false);
            var set = reach.accessors.Indexer(indexer, owner, isSetter: true);

            if(reach.absorbs || reach.hides)
            {
                return reach.Updated(compound, replay(), target => $"{get}({target})", $"{set}(__t, __k, __v)", operate);
            }

            return reach.Updated(indexer.DeclaringType is StructType, render(index.Receiver), render(index.Index), $"{get}(__t, __k)", $"{set}(__t, __k, __v)", operate("__o"), postfix);
        }

        var (property, receiverType, renderReceiver) = WrittenStatic.Of(compound.Target) switch
        {
            PropertyReferenceExpression implicitProperty => (implicitProperty.Property, reach.receiver, (Func<string>?)null),
            MemberAccessExpression { Member: PropertyResult found, IsConditional: false } access
                => (found.Property, reach.Held(access.Receiver), () => render(access.Receiver)),
            _ => (null, null, null),
        };

        if(property is null || IsAuto(property) || reach.Reaches(Narrowest(property), property.Modifiers.IsStatic, property.DeclaringType, receiverType))
        {
            return null;
        }

        var propertyOwner = Owner(property.DeclaringType!, property.Modifiers.IsStatic, receiverType!, reach.result);
        var getter = reach.accessors.Property(property, propertyOwner, isSetter: false);
        var setter = reach.accessors.Property(property, propertyOwner, isSetter: true);

        if(reach.absorbs)
        {
            var at = property.Modifiers.IsStatic ? new Replay(NoTarget(propertyOwner), NoTarget(propertyOwner), null) : replay();
            return reach.Updated(compound, at, holder => $"{getter}({holder})", $"{setter}(__t, __v)", operate);
        }

        var target = property.Modifiers.IsStatic ? NoTarget(propertyOwner) : Leading(property.DeclaringType, false, renderReceiver);

        return reach.Updated(InPlace(property), target, "(object?)null", $"{getter}(__t)", $"{setter}(__t, __v)", operate("__o"), postfix);
    }

    public static string? Unreached(CountedSlice slice, IMistType receiverType)
    {
        if(current is not { absorbs: false } reach)
        {
            return null;
        }

        if(!reach.Reaches(Narrowest(slice.Count), false, slice.Count.DeclaringType, receiverType))
        {
            return slice.Count.Name;
        }

        if(slice.Indexer is { } indexer && !reach.Reaches(Narrowest(indexer), false, indexer.DeclaringType, receiverType))
        {
            return "this[]";
        }

        return slice.Method is { } method && !reach.Reaches(method.Modifiers.Accessibility, false, method.DeclaringType, receiverType)
            ? method.Name
            : null;
    }

    public static string? Index(IndexExpression index, Func<Expression, string> render)
    {
        if(Reaching(index) is not { } reach
            || index.Indexer is not { } indexer
            || reach.Reaches(reach.Used(indexer, reads: true, writes: false), false, indexer.DeclaringType, reach.Held(index.Receiver)))
        {
            return null;
        }

        var getter = reach.accessors.Indexer(indexer, ClosedOwner(indexer.DeclaringType!, index.Receiver.Type, reach.result), isSetter: false);

        return $"{getter}({Receiver(index.Receiver, indexer.DeclaringType, render)}, {render(index.Index)})";
    }

    /// <summary>
    /// A method named as a value is a lambda over its accessor, cast to the function type so it converts in any
    /// position; an explicit receiver is bound once, as a method group's is, rather than read at each call.
    /// </summary>
    public static string? Function(FunctionReferenceExpression function, Func<Expression, string> render)
    {
        var method = function.Method;
        var reaching = Reaching(function);
        var receiverType = function.Receiver is { } held ? reaching?.Held(held) : null;

        if(reaching is not { } reach
            || (function.Receiver is null && reach.Copies(method))
            || reach.Reaches(method, receiverType ?? reach.receiver))
        {
            return null;
        }

        var accessor = reach.accessors.Method(method, Owner(method.DeclaringType!, method.Modifiers.IsStatic, receiverType ?? reach.receiver, reach.result))
            + (function.TypeArguments.Count == 0 ? "" : $"<{string.Join(", ", function.TypeArguments.Select(TypeNameEmitter.Emit))}>");
        var parameters = string.Join(", ", method.ParametersList.Select((_, i) => $"__p{i}"));
        var delegateType = TypeNameEmitter.Emit(function.Type);
        var completion = AsyncPromotion.IsPromoted(method) ? ".GetAwaiter().GetResult()" : "";

        var target = method.Modifiers.IsStatic ? null
            : function.Receiver is { } bound ? render(bound)
            : method.DeclaringType is StructType ? ReceiverSpelling.This
            : null;

        if(target is null)
        {
            var leading = Leading(method.DeclaringType, method.Modifiers.IsStatic, null);
            return $"(({delegateType})(({parameters}) => {accessor}({string.Join(", ", [leading, .. method.ParametersList.Select((_, i) => $"__p{i}")])}){completion}))";
        }

        return $"{reach.Bound()}({target}, __t => ({delegateType})(({parameters}) => {accessor}({string.Join(", ", ["__t", .. method.ParametersList.Select((_, i) => $"__p{i}")])}){completion}))";
    }

    private string Bound()
    {
        return accessors.Helper("Bound", name =>
        [
            $"private static __TResult {name}<__TTarget, __TResult>(__TTarget target, {TypeNames.Of("System.Func")}<__TTarget, __TResult> bind)",
            "{",
            "    return bind(target);",
            "}",
        ]);
    }

    private string When()
    {
        return accessors.Helper("When", name =>
        [
            $"private static void {name}<__T>(__T target, {TypeNames.Of("System.Action")}<__T> act)",
            "{",
            "    if(target is not null)",
            "    {",
            "        act(target);",
            "    }",
            "}",
        ]);
    }

    private static bool InPlace(Property property)
    {
        return !property.Modifiers.IsStatic && property.DeclaringType is StructType;
    }

    private (string Passed, string Getter, string Setter) Accessors(bool inPlace)
    {
        return inPlace
            ? ("in ", accessors.Helper("Get", name => [$"private delegate __T {name}<__TTarget, __TKey, __T>(in __TTarget target, __TKey key);"]),
                accessors.Helper("Set", name => [$"private delegate void {name}<__TTarget, __TKey, __T>(in __TTarget target, __TKey key, __T value);"]))
            : ("", TypeNames.Of("System.Func"), TypeNames.Of("System.Action"));
    }

    private string Coalesced(bool inPlace, string target, string key, string get, string set, string value)
    {
        var (passed, getter, setter) = Accessors(inPlace);
        var helper = accessors.Helper(inPlace ? "CoalescedInPlace" : "Coalesced", name =>
        [
            $"private static __T {name}<__TTarget, __TKey, __T>({passed}__TTarget target, __TKey key, {getter}<__TTarget, __TKey, __T> get, {setter}<__TTarget, __TKey, __T> set, {TypeNames.Of("System.Func")}<__T> value)",
            "{",
            "    var existing = get(target, key);",
            "    if(existing is not null)",
            "    {",
            "        return existing;",
            "    }",
            "",
            "    var assigned = value();",
            "    set(target, key, assigned);",
            "    return assigned;",
            "}",
        ]);

        return $"{helper}({target}, {key}, ({passed}__t, __k) => {get}, ({passed}__t, __k, __v) => {set}, () => {value})";
    }

    private string Updated(bool inPlace, string target, string key, string get, string set, string operation, string postfix)
    {
        var (passed, getter, setter) = Accessors(inPlace);
        var helper = accessors.Helper(inPlace ? "UpdatedInPlace" : "Updated", name =>
        [
            $"private static __T {name}<__TTarget, __TKey, __T>({passed}__TTarget target, __TKey key, {getter}<__TTarget, __TKey, __T> get, {setter}<__TTarget, __TKey, __T> set, {TypeNames.Of("System.Func")}<__T, __T> operate, bool postfix)",
            "{",
            "    var old = get(target, key);",
            "    var updated = operate(old);",
            "    set(target, key, updated);",
            "    return postfix ? old : updated;",
            "}",
        ]);

        return $"{helper}({target}, {key}, ({passed}__t, __k) => {get}, ({passed}__t, __k, __v) => {set}, __o => {operation}, {postfix})";
    }

    private bool Reaches(LookupResult member, MemberType created)
    {
        return member switch
        {
            FieldResult { Field: var field } => Reaches(field.Modifiers.Accessibility, false, field.DeclaringType, created),
            PropertyResult { Property: var property } => Reaches(Used(property, reads: false, writes: true), false, property.DeclaringType, created),
            _ => true,
        };
    }

    private bool Reaches(Accessibility accessibility, bool isStatic, MemberType? declaring, IMistType? receiverType)
    {
        if(isApart || hides)
        {
            return isApart;
        }

        if(relocatedTo is not null)
        {
            if(accessibility is not (Accessibility.Private or Accessibility.Protected))
            {
                return true;
            }

            for(var skipped = home.DeclaringType; skipped is not null && skipped != relocatedTo; skipped = skipped.DeclaringType)
            {
                if(ReferenceEquals(skipped, declaring)
                    || (accessibility == Accessibility.Protected && declaring is not null && DerivesFrom(skipped, declaring) && !Inherits(declaring, isStatic, receiverType)))
                {
                    return false;
                }
            }

            return true;
        }

        if(absorbs && Absorbed(accessibility, isStatic, declaring, receiverType))
        {
            return true;
        }

        return declaring is null || accessibility switch
        {
            Accessibility.Public => true,
            Accessibility.Internal => declaring.Assembly == home.Assembly,
            Accessibility.Private => Encloses(declaring),
            _ => DerivesFrom(home, declaring) && (isStatic || DerivesFrom(receiverType, home)),
        };
    }

    private bool Encloses(MistType declaring)
    {
        for(MistType? type = home; type is not null; type = type.DeclaringType)
        {
            if(ReferenceEquals(type, declaring))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool DerivesFrom(IMistType? type, MistType ancestor)
    {
        for(var current = type; current is not null; current = (Definition(current) as ConcreteType)?.BaseType)
        {
            if(ReferenceEquals(Definition(current), ancestor))
            {
                return true;
            }
        }

        return false;
    }

    internal static IMistType Owner(MemberType declaring, bool isStatic, params IMistType[] starts)
    {
        return !isStatic && declaring is StructType
            && starts.Select(start => OptionalUnion.InnerType(start) ?? start).FirstOrDefault(
                start => Definition(start) is StructType && DerivesFrom(start, declaring)) is { } holder
            ? holder
            : (isStatic && UnionSpecialization.Specializes(declaring) && ClosedOwner(declaring, starts) is not ConstructedType ? EnclosingOwner(declaring) : null) ?? CopiedOwner(declaring, starts);
    }

    private static IMistType CopiedOwner(MemberType declaring, IMistType[] starts)
    {
        var owner = ClosedOwner(declaring, starts);

        return ReferenceEquals(owner, declaring) && current?.relocatedTo is not null && IsWithinGeneric(declaring)
            ? NestedUnionPlacement.SkippedOwner(declaring) ?? owner
            : owner;
    }

    internal static IMistType ClosedOwner(MemberType declaring, params IMistType[] starts)
    {
        if(!IsWithinGeneric(declaring))
        {
            return declaring;
        }

        return starts.Select(start => ClosingOf(declaring, OptionalUnion.InnerType(start) ?? start, []))
            .FirstOrDefault(closing => closing is not null) ?? (IMistType)declaring;
    }

    private static ConstructedType? ClosingOf(MemberType declaring, IMistType start, HashSet<IMistType> seen)
    {
        for(var type = start; type is not null; type = BaseOf(type))
        {
            if(type is ConstructedType construction && ReferenceEquals(construction.Definition, declaring))
            {
                return construction;
            }

            if(type is TypeParameter parameter)
            {
                return !seen.Add(parameter) ? null : parameter.ConstraintsList.OfType<TypeConstraint>()
                    .Select(constraint => ClosingOf(declaring, constraint.ConstraintType, seen))
                    .FirstOrDefault(closing => closing is not null);
            }
        }

        return null;
    }

    private static bool IsWithinGeneric(MistType? type)
    {
        return type is MemberType member && (member.TypeParametersList.Count > 0 || IsWithinGeneric(member.DeclaringType));
    }

    private static IMistType? BaseOf(IMistType type)
    {
        return (type, Definition(type)) switch
        {
            (ConstructedType construction, ConcreteType { BaseType: { } baseType })
                => TypeSubstitution.ForReceiver(construction).Apply(baseType, interner: null),
            (_, ConcreteType { BaseType: var baseType }) => baseType,
            _ => null,
        };
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static Accessibility Narrowest(Property property)
    {
        return Narrowest(property.Getter, property.Setter, property.Modifiers.Accessibility);
    }

    private static Accessibility Narrowest(Indexer indexer)
    {
        return Narrowest(indexer.Getter, indexer.Setter, indexer.Modifiers.Accessibility);
    }

    private static Accessibility Narrowest(PropertyAccessor? getter, PropertyAccessor? setter, Accessibility declared)
    {
        return new[] { getter, setter }.OfType<PropertyAccessor>().Select(accessor => accessor.Accessibility).Aggregate(declared,
            (narrowest, access) => ProgramAnalysis.Declarations.IsAtLeast(narrowest, access) ? access
                : ProgramAnalysis.Declarations.IsAtLeast(access, narrowest) ? narrowest : Accessibility.Private);
    }

    private static bool IsAuto(Property property)
    {
        return AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter)
            && BackingStorage.DeclaredField(property) is null && property.Packed is null;
    }

    private static string Leading(MemberType? declaring, bool isStatic, Func<string>? renderReceiver)
    {
        return isStatic ? declaring is StructType ? "default" : "null" : renderReceiver?.Invoke() ?? ReceiverSpelling.This;
    }

    /// <summary>
    /// C# runs a struct's body on a copy where the receiver is readonly storage. An accessor takes the receiver by
    /// reference, so it would change that storage; the cast to its own type makes the copy.
    /// </summary>
    private static string Receiver(Expression receiver, MemberType? declaring, Func<Expression, string> render)
    {
        return declaring is StructType && BodyEmitter.NeedsWritableTemporary(receiver)
            ? $"({TypeNameEmitter.Emit(receiver.Type)})({render(receiver)})"
            : render(receiver);
    }

    private static string NoTarget(IMistType owner)
    {
        var type = TypeNameEmitter.Emit(owner);
        return Definition(owner) is StructType ? $"default({type})" : $"({type}?)null";
    }

    private static string Present(Storm.Runtime.SyntaxNode node)
    {
        return $"__reached{node.Span.Start}";
    }

    private string Reached(Expression expression, Property property, IMistType owner, string leading)
    {
        return IsAuto(property) && ReferenceEquals(expression, stored)
            ? $"{accessors.BackingField(property, owner)}({leading})"
            : $"{accessors.Property(property, owner, isSetter: false)}({leading})";
    }

    private string Write(Property property, IMistType owner, string target, IMistType slot, string value)
    {
        return IsAuto(property)
            ? $"{accessors.BackingField(property, owner)}({target}) = {value}"
            : absorbs ? Stored(target, "(object?)null", $"{accessors.Property(property, owner, isSetter: true)}(__t, __v)", Entered(slot, value))
            : $"{accessors.Property(property, owner, isSetter: true)}({target}, {value})";
    }

    private sealed class StoreScope : IDisposable
    {
        private readonly UnsafeReach reach;
        private readonly Expression? enclosing;

        public StoreScope(UnsafeReach reach, Expression target)
        {
            this.reach = reach;
            enclosing = reach.stored;
            reach.stored = target;
        }

        public void Dispose()
        {
            reach.stored = enclosing;
        }
    }
}