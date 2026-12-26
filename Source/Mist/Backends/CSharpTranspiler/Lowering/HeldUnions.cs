using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The type parameters a body tests a value of, or converts one of to <c>unknown</c>, and some closing fills with a
/// union that has a carrier. One C# generic serves every closing, so the test meets the carrier, and the conversion
/// boxes it for a later test to meet, where type-unions 8.5 asks about the object the union holds; both go through
/// <c>MistUnion.Held</c>, which answers that object and leaves any other value as it is. A test of the subject's own
/// type holds for the value as it stands, and a bare constant is not a type test, so neither is redirected. Closings
/// are followed through forwarding and slot answers, and a program that closes no such parameter with a union emits
/// the C# it would without this, except where one copy's closing makes a test C# refuses. An <c>unknown</c>
/// so holds the object and never the carrier, so a test that binds it as the parameter, or heads a property pattern
/// with it, asks the closing's witness to enter the union again. So does a test that binds a parameter filled with a
/// struct whose every refinement is its own C# type, since a value held elsewhere may be boxed at another one.
/// </summary>
internal sealed class HeldUnions : IDisposable
{
    internal const string Runtime = "MistUnion";

    [ThreadStatic]
    private static HashSet<TypeParameter>? opened;

    [ThreadStatic]
    private static HashSet<TypeParameter>? bound;

    [ThreadStatic]
    private static HashSet<TypeParameter>? filled;

    [ThreadStatic]
    private static HashSet<TypeParameter>? voidable;

    [ThreadStatic]
    private static HashSet<TypeParameter>? viewed;

    private readonly (HashSet<TypeParameter>? Opened, HashSet<TypeParameter>? Bound, HashSet<TypeParameter>? Filled, HashSet<TypeParameter>? Voidable, HashSet<TypeParameter>? Viewed, bool Splits, bool IsViewed) previous;

    private HeldUnions(HashSet<TypeParameter> parameters, HashSet<TypeParameter> rebound, HashSet<TypeParameter> closed, HashSet<TypeParameter> absent, HashSet<TypeParameter> seen, bool splitting = false, bool views = false)
    {
        previous = (opened, bound, filled, voidable, viewed, SplitsClosings, IsViewed);
        (opened, bound, filled, voidable, viewed, SplitsClosings, IsViewed) = (parameters, rebound, closed, absent, seen, splitting, views);
    }

    [field: ThreadStatic]
    public static bool SplitsClosings { get; private set; }

    [field: ThreadStatic]
    public static bool IsViewed { get; private set; }

    public static bool Used => opened is { Count: > 0 } || Enters || IsViewed || filled?.Any(LocalLifetimes.EntersOpen) == true;

    public static bool Reenters => bound is { Count: > 0 };

    public static bool Enters => UnknownLocationRelays.Lent.Concat(UnknownAccessorRelays.Lent).Any(IsFilled);

    public static string Contract => TypeNames.Of($"{Runtime}.ICarrier");

    public static IDisposable Enter(ProgramModelClass model)
    {
        var roots = EmittedSources.Bodies(model).Select(root => root.Root).ToList();
        var fills = Fills(SlotSensitivity.Closings(model, roots), SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0));
        fills.AddRange(ClosingWitnesses.Viewed.Select(each => (each.Taken, (IMistType)each.Stored)));
        var filled = Reached(fills, HoldsCarrier);
        var absent = Reached(fills, AdmitsVoid);
        var seen = Reached(fills, HoldsView);

        if(filled.Count == 0 && seen.Count == 0)
        {
            return new HeldUnions([], [], [], absent, []);
        }

        var nodes = roots.SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        var targets = nodes.SelectMany(node => ValueTargets.Of(node, model.TypeInterner))
            .Concat(EmittedSources.Types(model).SelectMany(type => ValueTargets.Declared(type, model.TypeInterner)))
            .Concat(SourceTypes.ExtensionsOf(model).SelectMany(ValueTargets.Getters))
            .Select(target => (target.From, target.To));
        var boxed = nodes.SelectMany(Subjects).Select(Parameter)
            .Concat(targets.Concat(nodes.SelectMany(Conversions)).SelectMany(pair => Boxed(pair.From, pair.To)))
            .OfType<TypeParameter>().Where(filled.Contains);
        var rebuilt = nodes.OfType<Pattern>().Select(Rebuilt).OfType<TypeParameter>()
            .Where(parameter => (filled.Contains(parameter) || seen.Contains(parameter)) && ClosingWitnesses.IsWitnessed(parameter));

        return new HeldUnions(Set(boxed), Set(rebuilt), filled, absent, seen, nodes.OfType<TypeTestPattern>().Any(test => Splits(test, filled)),
            model.TypeInterner.ConstructedTypes.Any(closing => Views(closing, filled)));
    }

    public static IDisposable Enter(IEnumerable<TypeParameter> parameters, IEnumerable<TypeParameter>? rebound = null, bool splitting = false, bool views = false, IEnumerable<TypeParameter>? seen = null)
    {
        var closed = Set(parameters);
        return new HeldUnions(closed, Set(rebound ?? []), closed, closed, Set(seen ?? []), splitting, views);
    }

    public static bool AdmitsVoid(TypeParameter parameter)
    {
        return voidable?.Contains(parameter) == true;
    }

    public static bool IsFilled(IMistType type)
    {
        return Parameter(BodyEmitter.Unaliased(TypeNameEmitter.Closed(type))) is { } parameter && filled?.Contains(parameter) == true;
    }

    public static bool IsCopiedWithCarrier(IMistType type)
    {
        return Stored(BodyEmitter.Unaliased(type)) is { } parameter && filled?.Contains(parameter) == true
            && UnknownUnions.Carrier(BodyEmitter.Unaliased(TypeNameEmitter.Closed(type))) is not null;
    }

    public static HashSet<TypeParameter> Filled(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<(Method Slot, Method Answer)> answers)
    {
        return Reached(Fills(closings, answers), HoldsCarrier);
    }

    public static HashSet<TypeParameter> Voidable(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<(Method Slot, Method Answer)> answers)
    {
        return Reached(Fills(closings, answers), AdmitsVoid);
    }

    private static List<(TypeParameter Parameter, IMistType Argument)> Fills(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<(Method Slot, Method Answer)> answers)
    {
        return [.. closings.SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments)),
            .. answers.SelectMany(answer => answer.Answer.TypeParametersList.Zip(answer.Slot.TypeParametersList.Cast<IMistType>()))];
    }

    private static HashSet<TypeParameter> Reached(
        List<(TypeParameter Parameter, IMistType Argument)> fills, Func<IMistType, HashSet<TypeParameter>, bool> holds)
    {
        var filled = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var before = -1;

        while(filled.Count != before)
        {
            before = filled.Count;

            foreach(var (parameter, argument) in fills)
            {
                if(holds(argument, filled))
                {
                    _ = filled.Add(parameter);
                }
            }
        }

        return filled;
    }

    public static bool IsTested(IMistType? subject)
    {
        return Parameter(subject) is { } parameter && opened?.Contains(parameter) == true;
    }

    public static bool Boxes(IMistType from)
    {
        return Stored(from) is { } parameter && opened?.Contains(parameter) == true;
    }

    public static IEnumerable<TypeParameter> Boxed(IMistType from, IMistType to)
    {
        if(UnknownUnions.HoldsUnknown(to))
        {
            return Stored(BodyEmitter.Unaliased(from)) is { } parameter ? [parameter] : [];
        }

        return TypeNameEmitter.TupleSlots(from) is { } held && TypeNameEmitter.TupleSlots(to) is { } slots
            ? held.Zip(slots).SelectMany(pair => Boxed(pair.First, pair.Second))
            : [];
    }

    public static TypeParameter? Entered(Pattern test, IMistType? subject)
    {
        return subject is not null && Rebuilt(test) is { } parameter && bound?.Contains(parameter) == true
            && (UnknownUnions.HoldsUnknown(subject) || (viewed?.Contains(parameter) == true && HoldsAnother(subject, parameter)))
            ? parameter
            : null;
    }

    private static bool HoldsAnother(IMistType subject, TypeParameter parameter)
    {
        var held = BodyEmitter.Unaliased(TypeNameEmitter.Closed(subject));
        return (OptionalUnion.InnerType(held) ?? held) is not UnionType && !ReferenceEquals(Stored(held), parameter);
    }

    public static bool Tests(Pattern pattern, IMistType? subject)
    {
        return subject is not null && Stored(subject) is not null && AsksType(pattern, subject);
    }

    public static bool Decides(Pattern pattern, IMistType subject)
    {
        return IsTested(subject) && Decidable(pattern, subject);
    }

    public static bool IsTest(Pattern pattern, IMistType? subject)
    {
        return pattern is TypeTestPattern or PropertyPattern or TuplePattern && Tests(pattern, subject);
    }

    public static string Held(Pattern test, IMistType? subject, string value)
    {
        if(!IsTested(subject))
        {
            return $"(object){value}";
        }

        var asked = Asked(test);
        var closed = asked is null ? null : BodyEmitter.Unaliased(TypeNameEmitter.Closed(asked));
        var itself = closed is TypeParameter || (closed is not null && UnknownUnions.Carrier(closed) is not null);
        return $"{TypeNames.Of(Runtime)}.Held{(itself ? $"<{TypeNameEmitter.EmitUnannotated(closed!)}>" : "")}({value})";
    }

    public static (string Opening, string Closing) Reading => ($"{TypeNames.Of(Runtime)}.Held(", ")");

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("#nullable enable");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {Runtime}");
        using(writer.Block())
        {
            writer.WriteLine("internal interface ICarrier");
            using(writer.Block())
            {
                writer.WriteLine("object Payload { get; }");
                if(Enters)
                {
                    writer.WriteLine("object? Enter(object? value);");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static object? Held(object? value) => value is ICarrier carrier ? carrier.Payload : value;");
            writer.WriteBlankLine();
            writer.WriteLine("public static object? Held<TAsked>(object? value) => value is TAsked ? value : Held(value);");
            if(Enters)
            {
                writer.WriteBlankLine();
                writer.WriteLine("public static T Enter<T>(object? value) => (T)(default(T) is ICarrier carrier ? carrier.Enter(value) : value)!;");
                writer.WriteLine("public static bool Fits<T>(object? value) => (default(T) is ICarrier carrier ? carrier.Enter(value) : value) is T || (value is null && default(T) is null);");
            }
        }
    }

    public void Dispose()
    {
        (opened, bound, filled, voidable, viewed, SplitsClosings, IsViewed) = previous;
    }

    internal static bool Splits(TypeTestPattern test, HashSet<TypeParameter> filled)
    {
        return test.Constituent is { } entry && Parameter(BodyEmitter.Unaliased(entry)) is { } parameter && filled.Contains(parameter);
    }

    internal static bool Views(ConstructedType closing, HashSet<TypeParameter> filled)
    {
        return closing.Definition is IHasTypeParameters generic
            && generic.TypeParametersList.Zip(closing.TypeArguments).Any(pair => UnknownUnions.HoldsUnknown(pair.Second) && filled.Contains(pair.First));
    }

    private static HashSet<TypeParameter> Set(IEnumerable<TypeParameter> parameters)
    {
        return new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance);
    }

    private static bool AdmitsVoid(IMistType argument, HashSet<TypeParameter> voidable)
    {
        return OptionalUnion.IsVoid(BodyEmitter.Unaliased(argument)) || HoldsCarrier(argument, voidable);
    }

    private static bool HoldsCarrier(IMistType argument, HashSet<TypeParameter> filled)
    {
        return argument switch
        {
            TypeAlias { AliasedType: { } aliased } => HoldsCarrier(aliased, filled),
            RefinedType refined => HoldsCarrier(refined.BaseType, filled),
            UnionType union => OptionalUnion.InnerType(union) is not { } present || HoldsCarrier(present, filled),
            LiftedType { Value: TypePackValue pack } => pack.Elements.Any(element => HoldsCarrier(element, filled)),
            SpreadType spread => HoldsCarrier(spread.Operand, filled),
            _ => Parameter(argument) is { } parameter && filled.Contains(parameter),
        };
    }

    private static bool HoldsView(IMistType argument, HashSet<TypeParameter> viewed)
    {
        var present = OptionalUnion.InnerType(argument) ?? argument;
        return TypeNameEmitter.HasView(present) || (Parameter(BodyEmitter.Unaliased(present)) is { } parameter && viewed.Contains(parameter));
    }

    private static IEnumerable<IMistType?> Subjects(object node)
    {
        return node switch
        {
            IsPatternExpression test => [test.Scrutinee.Type],
            SwitchExpression choice => [choice.Scrutinee.Type],
            PropertyPattern property => property.Subpatterns.Select(member => member.MemberType),
            ListPattern list => list.Elements.Select(element => element.ScrutineeType),
            TuplePattern tuple => TypeNameEmitter.TupleSlots(tuple.TestedType ?? tuple.Constituent ?? tuple.NarrowedType) ?? [],
            _ => [],
        };
    }

    internal static IEnumerable<(IMistType From, IMistType To)> Conversions(object node)
    {
        return node switch
        {
            ImplicitConversionExpression conversion => [(conversion.Operand.Type, conversion.ParameterType ?? conversion.TargetType)],
            CastExpression cast => [(cast.Operand.Type, cast.ParameterType ?? cast.Type)],
            AsExpression conversion => [(conversion.Operand.Type, conversion.TargetType)],
            InvocationExpression { Receiver: MemberAccessExpression callee, Method: { } method } when ExtensionCalls.Extended(method) is { } extended => [(callee.Receiver.Type, extended)],
            FunctionReferenceExpression { Receiver: { } receiver } reference when ExtensionCalls.Extended(reference.Method) is { } extended => [(receiver.Type, extended)],
            ExtensionPropertyAccessExpression { Property.Modifiers.IsStatic: false, Block.ResolvedReceiverType: { } extended } access => [(access.Receiver.Type, extended)],
            _ => [],
        };
    }

    private static TypeParameter? Rebuilt(Pattern test)
    {
        return test is TypeTestPattern { Binding: not null } or PropertyPattern && Asked(test) is { } asked
            ? BodyEmitter.Unaliased(TypeNameEmitter.Closed(asked)) as TypeParameter
            : null;
    }

    private static TypeParameter? Stored(IMistType type)
    {
        return Parameter(OptionalUnion.InnerType(type) is { } present ? BodyEmitter.Unaliased(present) : type);
    }

    private static TypeParameter? Parameter(IMistType? type)
    {
        return type is TypeParameter parameter ? TypeParameterReach.Declared(parameter) : null;
    }

    private static bool AsksType(Pattern pattern, IMistType subject)
    {
        return pattern switch
        {
            NegatedPattern negated => AsksType(negated.Operand, subject),
            ConjunctionPattern conjunction => conjunction.Operands.Any(operand => AsksType(operand, subject)),
            DisjunctionPattern disjunction => disjunction.Operands.Any(operand => AsksType(operand, subject)),
            _ => Asked(pattern) is { } asked && !ReferenceEquals(asked, subject) && (IsTested(subject) || IsForeign(asked, subject)),
        };
    }

    // C# refuses to test a value for a type it can never hold, so the copy that closes a parameter with one asks its boxed value.
    private static bool IsForeign(IMistType asked, IMistType subject)
    {
        var held = BodyEmitter.Unaliased(TypeNameEmitter.Closed(subject));
        var present = ConversionRelation.Unrefined(BodyEmitter.Unaliased(TypeNameEmitter.Closed(OptionalUnion.InnerType(held) ?? held)));
        var tested = ConversionRelation.Unrefined(BodyEmitter.Unaliased(TypeNameEmitter.Closed(asked)));
        return IsConcrete(present) && (IsConcrete(tested) || IsDeclaredAbstract(tested))
            && !(present is ITupleType && tested is ITupleType)
            && tested.FullyQualifiedName is not ("System.ValueType" or "System.Enum")
            && (IsSealedText(present, tested) || !PatternAnalyzer.HeldValueMightMatch(present, tested))
            && TypeNameEmitter.EmitAsPatternType(present) != TypeNameEmitter.EmitAsPatternType(tested);
    }

    private static bool IsSealedText(IMistType present, IMistType tested)
    {
        return present.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName && IsDeclaredAbstract(tested) && !ConversionRelation.Inherits(present, tested);
    }

    private static bool IsDeclaredAbstract(IMistType type)
    {
        return type is AbstractType { DeclarationNode: not null } or ConstructedType { Definition: AbstractType { DeclarationNode: not null } };
    }

    private static bool IsConcrete(IMistType type)
    {
        return type is not TypeParameter
            && (TypeNameEmitter.IsValueKind(type) || type is ClassType or ConstructedType { Definition: ClassType });
    }

    private static bool Decidable(Pattern pattern, IMistType subject)
    {
        return pattern switch
        {
            NegatedPattern negated => Decidable(negated.Operand, subject),
            ConjunctionPattern conjunction => conjunction.Operands.TakeWhile(operand => !IsTest(operand, subject)).All(operand => Decidable(operand, subject)),
            DisjunctionPattern disjunction => disjunction.Operands.All(operand => Decidable(operand, subject)),
            CatchAllPattern => true,
            _ => Asked(pattern) is not null,
        };
    }

    public static IMistType? Asked(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern { TestsAbsence: false } test => test.NarrowedType,
            PropertyPattern { TypeTest: { TestsAbsence: false } heading } => heading.NarrowedType,
            TuplePattern tuple => tuple.TestedType,
            _ => null,
        };
    }
}