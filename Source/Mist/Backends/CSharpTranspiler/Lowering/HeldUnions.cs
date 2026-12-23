using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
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
/// The type parameters a body tests a value of and some closing fills with a union that has a carrier. One C#
/// generic serves every closing, so its test meets the carrier where type-unions 8.5 asks about the object the
/// union holds; a test of such a value goes through <c>MistUnion.Held</c>, which answers that object and leaves any
/// other value as it is. A test of the subject's own type holds for the value as it stands, and a bare constant is
/// not a type test, so neither is redirected. Closings are followed through forwarding and slot answers, and a
/// program that closes no tested parameter with a union emits the C# it would without this, except where one copy's
/// optional closing makes a test C# refuses.
/// </summary>
internal sealed class HeldUnions : IDisposable
{
    internal const string Runtime = "MistUnion";

    [ThreadStatic]
    private static HashSet<TypeParameter>? tested;

    [ThreadStatic]
    private static HashSet<TypeParameter>? filled;

    private readonly (HashSet<TypeParameter>? Tested, HashSet<TypeParameter>? Filled) previous;

    private HeldUnions(HashSet<TypeParameter> parameters, HashSet<TypeParameter> closed)
    {
        previous = (tested, filled);
        (tested, filled) = (parameters, closed);
    }

    public static bool Used => tested is { Count: > 0 } || Enters;

    public static bool Enters => UnknownLocationRelays.Lent.Any(IsFilled);

    public static string Contract => TypeNames.Of($"{Runtime}.ICarrier");

    public static IDisposable Enter(ProgramModelClass model)
    {
        var roots = SourceBodies.Of(model).Select(root => root.Root).ToList();
        var filled = Filled(SlotSensitivity.Closings(model, roots), SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0));

        return new HeldUnions(filled.Count == 0 ? [] : roots.SelectMany(BodyWalker.DescendantsAndSelf).SelectMany(Subjects)
            .Select(Parameter).OfType<TypeParameter>().Where(filled.Contains).ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance), filled);
    }

    public static IDisposable Enter(IEnumerable<TypeParameter> parameters)
    {
        var filled = new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance);
        return new HeldUnions(filled, filled);
    }

    public static bool IsFilled(IMistType type)
    {
        return Parameter(BodyEmitter.Unaliased(TypeNameEmitter.Closed(type))) is { } parameter && filled?.Contains(parameter) == true;
    }

    public static HashSet<TypeParameter> Filled(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<(Method Slot, Method Answer)> answers)
    {
        var fills = closings.SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments))
            .Concat(answers.SelectMany(answer => answer.Answer.TypeParametersList.Zip(answer.Slot.TypeParametersList.Cast<IMistType>())))
            .ToList();
        var filled = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var before = -1;

        while(filled.Count != before)
        {
            before = filled.Count;

            foreach(var (parameter, argument) in fills)
            {
                if(HoldsCarrier(argument, filled))
                {
                    _ = filled.Add(parameter);
                }
            }
        }

        return filled;
    }

    public static bool IsTested(IMistType? subject)
    {
        return Parameter(subject) is { } parameter && tested?.Contains(parameter) == true;
    }

    public static bool Tests(Pattern pattern, IMistType? subject)
    {
        return Parameter(subject) is not null && AsksType(pattern, subject!);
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
            }
        }
    }

    public void Dispose()
    {
        (tested, filled) = previous;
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

    private static TypeParameter? Parameter(IMistType? type)
    {
        return type is PackElementType element ? element.Pack : type as TypeParameter;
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

    // C# refuses to test an optional for a type it can never hold, so the copy a closing gives one asks its boxed value.
    private static bool IsForeign(IMistType asked, IMistType subject)
    {
        if(OptionalUnion.InnerType(BodyEmitter.Unaliased(TypeNameEmitter.Closed(subject))) is not { } inner)
        {
            return false;
        }

        var present = ConversionRelation.Unrefined(BodyEmitter.Unaliased(TypeNameEmitter.Closed(inner)));
        var tested = ConversionRelation.Unrefined(BodyEmitter.Unaliased(TypeNameEmitter.Closed(asked)));
        return IsConcrete(present) && (IsConcrete(tested) || tested is AbstractType { DeclarationNode: not null })
            && !(present is ITupleType && tested is ITupleType)
            && tested.FullyQualifiedName is not ("System.ValueType" or "System.Enum")
            && !PatternAnalyzer.HeldValueMightMatch(present, tested)
            && TypeNameEmitter.EmitAsPatternType(present) != TypeNameEmitter.EmitAsPatternType(tested);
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

    private static IMistType? Asked(Pattern pattern)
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