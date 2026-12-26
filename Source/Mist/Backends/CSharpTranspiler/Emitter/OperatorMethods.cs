using System.Globalization;
using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An operator or a conversion emitted as a static method that every use calls (runtime-dependent-values design,
/// <em>Identity by value: conversions and nested types</em>). A C# operator takes its operands and nothing else, and
/// must convert to or from, or take, the very type declaring it. A value-routed type's operator whose operands do not
/// carry every slot takes the values as the hidden leading parameters every static member takes, and each use passes
/// those of the closing it converts to or found the operator through, which is the one place that knows them. One that
/// names the declaring type only at another closing, such as an addition of a Ring at 1 and an int declared inside the
/// Ring at Capacity, is a method on either route, because C# refuses it as an operator, and so is a conversion C# has no
/// operator for (<see cref="IsRefusedConversion"/>). C# keeps two conversions from
/// one source apart by their target but two methods only by their parameters, so a conversion out of the declaring type
/// spells the target it was declared with in its name; one into the declaring type erases to that type at every closing.
/// A construction factory or a default witness travels the same way: a C# operator reads it from an operand of the
/// declaring type (<see cref="OperandFactories"/>, <see cref="OperandDefaults"/>), and an operator that is a method takes
/// it from its caller. A conversion takes one only when its body reads one (<see cref="ReadsHidden"/>), because a generic
/// type's static initializer has none to pass.
/// </summary>
internal static class OperatorMethods
{
    [ThreadStatic]
    private static Dictionary<CastOperator, HiddenKinds>? reading;

    public static bool Applies(Method? op)
    {
        if(op is Operator && IntrinsicCloneEmitter.Forwards(op.Modifiers, op.DeclaringType))
        {
            return IsConfined(op);
        }

        if(op is not { IsSupplied: false, DeclaringType: MemberType declaring } || declaring is ConcreteType { IsSupplied: true })
        {
            return false;
        }

        var distinct = OverloadNames.Of(op) is not null;
        var signature = op switch
        {
            CastOperator { CopiesClone: false, ClonesThrough: null } conversion => new List<IMistType> { conversion.TargetType, conversion.SourceParameter.Type },
            Operator { TypeParametersList.Count: 0 } => op.ParametersList.Select(parameter => parameter.Type).ToList(),
            _ => null,
        };

        return signature is not null
            && (distinct
                || IsCopied(declaring)
                || CoincidesInACopy(op, declaring)
                || IsConfined(op)
                || (op is CastOperator cast && (HasUnknownSource(cast) || IsRefusedConversion(cast, declaring) || LacksHidden(cast, declaring) || ViewConversions.IsMethod(cast)))
                || !signature.Exists(type => IsDeclaring(type, declaring))
                || LacksSlot(op, declaring));
    }

    private static bool LacksSlot(Method op, MemberType declaring)
    {
        using var declared = TypeNameEmitter.Unsubstituted();
        return SlotRoutes.ValueRouted(declaring).Concat(ClosingWitnesses.HoldsAbsences ? ClosingWitnesses.Stored(declaring).Where(ClosingWitnesses.IsPlain) : [])
            .Any(slot => BodyEmitter.OperandRead(op, slot) is null);
    }

    private static bool IsCopied(MemberType declaring)
    {
        return UnionSpecialization.Specializes(declaring) && declaring.TypeParametersList.Exists(parameter => !SlotRoutes.IsValueRouted(parameter));
    }

    private static bool CoincidesInACopy(Method op, MemberType declaring)
    {
        var declared = op is CastOperator cast ? Declared(cast) : op;

        return declaring is ConcreteType owner && UnionSpecialization.CoincidesInACopy(declared, copy => Coincides(declared,
            Family(owner).FindAll(other => !ReferenceEquals(other, declared) && other.TypeParametersList.Count == 0), copy, OperatorSignature));
    }

    private static bool Coincides(Method declared, List<Method> rivals, TypeSubstitution copy, Func<Method, string> signature)
    {
        // C# overloads on no nullable annotation, so a closing can also join a T and a T?.
        using var unannotated = TypeNameEmitter.Oblivious();
        using var closed = TypeNameEmitter.Substituting(copy);
        var own = signature(declared);

        return rivals.Exists(other => signature(other) == own);
    }

    private static List<Method> Family(ConcreteType declaring)
    {
        return [.. declaring.OperatorsList, .. declaring.CastOperatorsList];
    }

    private static string OperatorSignature(Method op)
    {
        var (name, target) = op is CastOperator cast ? ("conversion", TypeNameEmitter.Emit(cast.TargetType)) : (op.Name, "");
        return $"{name}({string.Join(",", op.ParametersList.Select(OverloadNames.ParameterKey))}){target}";
    }

    /// <summary>
    /// C# requires an operator to be public. A protected type's operator that names a copy emitted once per closing is
    /// more visible than the copy, which is internal at the top level, so it is a method no wider than the copy.
    /// </summary>
    private static bool IsConfined(Method op)
    {
        return MemberAccessibility.IsWithinProtected(op.DeclaringType)
            && op.ParametersList.Select(parameter => parameter.Type).Append((op as CastOperator)?.TargetType ?? op.ReturnType)
                .Any(type => !UnionSpecialization.Admits(type, op.Modifiers.Accessibility, op.DeclaringType!));
    }

    public static MemberModifiers Modifiers(Method op)
    {
        return Applies(op) && IsConfined(op) ? op.Modifiers with { Accessibility = Accessibility.Internal } : op.Modifiers;
    }

    private static bool LacksHidden(CastOperator cast, MemberType declaring)
    {
        return !IsDeclaring(cast.SourceParameter.Type, declaring) && ReadsHidden(cast) != HiddenKinds.None;
    }

    private static HiddenKinds ReadsHidden(CastOperator cast)
    {
        var declared = Declared(cast);

        if(ConstructorWitnesses.StaticParameters(declared).Count == 0 && DefaultWitnesses.StaticParameters(declared).Count == 0)
        {
            return HiddenKinds.None;
        }

        if(reading is not null)
        {
            _ = reading.TryAdd(declared, HiddenKinds.None);
            return reading[declared];
        }

        reading = new Dictionary<CastOperator, HiddenKinds>(ReferenceEqualityComparer.Instance) { [declared] = HiddenKinds.None };

        try
        {
            var settled = false;

            while(!settled)
            {
                var known = reading.ToList();
                known.ForEach(entry => reading[entry.Key] = entry.Value | BodyEmitter.OwnHiddenReads(entry.Key));
                settled = reading.Count == known.Count && known.TrueForAll(entry => reading[entry.Key] == entry.Value);
            }

            return reading[declared];
        }
        finally
        {
            reading = null;
        }
    }

    public static IReadOnlyList<(ConstructorFactoryWitness Witness, string Source)> OperandFactories(Method op)
    {
        if(ConstructorWitnesses.StaticParameters(op) is not { Count: > 0 } stored || TakesFactories(op))
        {
            return [];
        }

        return [.. stored.Zip(FromOperand(op, ConstructorWitnesses.Names(stored), ConstructorWitnesses.DefaultArguments(stored)))];
    }

    public static IReadOnlyList<(IMistType Passed, string Source)> OperandDefaults(Method op)
    {
        return DefaultWitnesses.StaticParameters(op) is { Count: > 0 } stored && !TakesDefaults(op)
            ? [.. stored.Zip<IMistType, string>(FromOperand(op, stored.Select(DefaultConstraintWitness.Name), stored.Select(DefaultWitnesses.CompatibilityArgument)))]
            : [];
    }

    private static IEnumerable<string> FromOperand(Method op, IEnumerable<string> names, IEnumerable<string> absent)
    {
        var carriers = op.ParametersList.FindAll(parameter => IsDeclaring(parameter.Type, op.DeclaringType!));
        var present = carriers.Find(parameter => OptionalUnion.InnerType(BodyEmitter.Unaliased(TypeNameEmitter.Closed(parameter.Type))) is null);

        return carriers.Count == 0 ? [] : names.Zip(absent, (name, fallback) => present is not null ? $"{IdentifierSpelling.Of(present.Name)}.{name}"
            : $"({string.Join(" ?? ", carriers.Select(parameter => $"{IdentifierSpelling.Of(parameter.Name)}?.{name}").Append($"({fallback})"))})");
    }

    public static bool TakesFactories(Method op)
    {
        return ConstructorWitnesses.StaticParameters(op).Count > 0 && Takes(op, HiddenKinds.Factories);
    }

    public static bool TakesDefaults(Method op)
    {
        return DefaultWitnesses.StaticParameters(op).Count > 0 && Takes(op, HiddenKinds.Defaults);
    }

    private static bool Takes(Method op, HiddenKinds value)
    {
        return op is CastOperator cast ? ReadsHidden(cast).HasFlag(value) && (CastLowering.ByLocation(cast) || Applies(cast)) : CarriedOperator.Applies(op as Operator);
    }

    public static (Method Operation, IMistType Owner)? HiddenCall(Expression expression)
    {
        if(AsyncOperators.Called(expression) is not { } op || !(TakesFactories(op) || TakesDefaults(op)))
        {
            return null;
        }

        return expression switch
        {
            BinaryExpression binary => (op, Owner(op, converted: null, binary.OperatorClosing)),
            UnaryExpression unary => (op, Owner(op, converted: null, unary.OperatorClosing)),
            CompoundAssignmentExpression compound => (op, Owner(op, converted: null, compound.OperatorClosing)),
            CastExpression cast => (op, Owner(op, cast.Type, cast.OperatorClosing)),
            ImplicitConversionExpression conversion => (op, Owner(op, conversion.Type, conversion.OperatorClosing)),
            _ => null,
        };
    }

    public static List<string> HiddenArguments(Method op, IMistType owner)
    {
        var defaults = TakesDefaults(op) ? DefaultWitnesses.Arguments(DefaultWitnesses.StaticParameters(op), owner) ?? [] : [];
        return TakesFactories(op) ? [.. defaults, .. ConstructorWitnesses.Arguments(ConstructorWitnesses.StaticParameters(op), owner)] : defaults;
    }

    public static IEnumerable<string> HiddenParameters(CastOperator cast)
    {
        return (TakesDefaults(cast) ? DefaultWitnesses.StaticParameters(cast).Select(DefaultConstraintWitness.Parameter) : [])
            .Concat(TakesFactories(cast) ? ConstructorWitnesses.Parameters(ConstructorWitnesses.StaticParameters(cast)) : []);
    }

    public static bool HasUnknownSource(CastOperator cast)
    {
        return BodyEmitter.Unaliased(cast.SourceParameter.Type) is UnknownType;
    }

    public static bool IsDynamic(IMistType end)
    {
        using var declared = TypeNameEmitter.Unsubstituted();
        return DynamicOperands.Spells(end);
    }

    /// <summary>
    /// C# has no conversion operator to or from an interface, <c>object</c> or <c>dynamic</c>, or between a class and one it derives
    /// from; between a struct and its base it refuses only a second one beside the widening
    /// <see cref="StructConversionEmitter"/> writes.
    /// </summary>
    private static bool IsRefusedConversion(CastOperator cast, MemberType declaring)
    {
        var target = Converted(cast.TargetType);
        var source = Converted(cast.SourceParameter.Type);
        var self = declaring.TypeParametersList.Count == 0 ? (IMistType)declaring : new ConstructedType(declaring, declaring.TypeParametersList);

        return IsInterfaceOrObject(target) || IsInterfaceOrObject(source) || IsDynamic(target) || IsDynamic(source) || IsSlotBase(target) || IsSlotBase(source)
            || (declaring is ClassType
                ? new[] { target, source }.Any(end => ConversionRelation.Inherits(self, end) || ConversionRelation.Inherits(end, self))
                : ConversionRelation.Inherits(self, target));
    }

    private static IMistType Converted(IMistType type)
    {
        var written = BodyEmitter.Unaliased(type);
        return OptionalUnion.InnerType(written) is { } inner && TypeNameEmitter.IsReferenceKind(inner) ? BodyEmitter.Unaliased(inner) : written;
    }

    private static bool IsSlotBase(IMistType end)
    {
        using var declared = TypeNameEmitter.Unsubstituted();
        return SlotBases.Answered(end) is not null;
    }

    private static bool IsInterfaceOrObject(IMistType type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type)
            is AbstractType or UnknownType or ClassType { FullyQualifiedName: "System.Object" };
    }

    public static string Name(Method op, IMistType? owner)
    {
        var name = Name(op);

        if(owner is not ConstructedType closing || op.DeclaringType is not ConcreteType declaring
            || (UnionSpecialization.Specializes(declaring) && !(ReferenceEquals(closing.Definition, declaring) && IsCopied(declaring)))
            || UnionSpecialization.ClosingOfCopy(declaring, closing) is not { } copy)
        {
            return name;
        }

        var declared = op is CastOperator cast ? Declared(cast) : op;
        var family = Family(declaring);

        return Coincides(declared, family.FindAll(other => !ReferenceEquals(other, declared) && other.TypeParametersList.Count == 0), copy, Signature)
            ? $"{name}__o{family.IndexOf(declared).ToString(CultureInfo.InvariantCulture)}"
            : name;
    }

    private static string Signature(Method op)
    {
        return $"{Name(op)}({string.Join(",", op.ParametersList.Select(OverloadNames.ParameterKey))})";
    }

    public static string Name(Method op)
    {
        var name = op switch
        {
            CastOperator conversion when ViewConversions.IsMethod(conversion) => ViewConversions.Name(conversion),
            CastOperator conversion => TargetName(conversion.IsImplicit ? "__Implicit" : "__Explicit", Declared(conversion)),
            _ => $"__{IdentifierSpelling.Of(op.Name)}",
        };

        return OverloadNames.Of(op is CastOperator cast ? Declared(cast) : op) is { } distinct ? $"{name}\u01C0{distinct}" : name;
    }

    private static string TargetName(string prefix, CastOperator conversion)
    {
        return BodyEmitter.Unaliased(conversion.TargetType) is var target
            && ReferenceEquals(target is ConstructedType constructed ? constructed.Definition : target, conversion.DeclaringType)
            ? prefix
            : DistinctNames.Of($"{prefix}_{Escaped(conversion.TargetType.FullyQualifiedName)}", DistinctNames.Key(conversion.TargetType));
    }

    internal static CastOperator Declared(CastOperator conversion)
    {
        return conversion is { DeclarationNode: { } node, DeclaringType: ConcreteType declaring }
            ? declaring.CastOperatorsList.Find(declared => ReferenceEquals(declared.DeclarationNode, node)) ?? conversion
            : conversion;
    }

    private static string Escaped(string name)
    {
        var escaped = new StringBuilder();

        foreach(var character in name)
        {
            _ = character switch
            {
                _ when char.IsAsciiLetterOrDigit(character) => escaped.Append(character),
                '_' => escaped.Append("_u"),
                '.' => escaped.Append("_d"),
                _ => escaped.Append(CultureInfo.InvariantCulture, $"_x{(int)character:x4}"),
            };
        }

        return escaped.ToString();
    }

    public static string Call(Method op, IMistType owner, IEnumerable<string> arguments, DiagnosticBag? diagnostics)
    {
        if(op is CastOperator cast && ViewConversions.IsMethod(cast))
        {
            return ViewConversions.Enter(cast, owner, string.Concat(arguments));
        }

        var values = BodyEmitter.SlotValues(owner, diagnostics);

        return $"{TypeNameEmitter.EmitNamed(owner)}.{Name(op, owner)}({string.Join(", ", values.Concat(HiddenArguments(op, owner)).Concat(arguments))})";
    }

    public static IMistType Owner(Method op, IMistType? converted, TypeSubstitution closing)
    {
        var declaring = op.DeclaringType!;

        if(converted is not null
            && BodyEmitter.Unaliased(TypeNameEmitter.Closed(OptionalUnion.InnerType(converted) ?? converted)) is var written
            && ReferenceEquals(written is ConstructedType constructed ? constructed.Definition : written, declaring))
        {
            return written;
        }

        return TypeNameEmitter.Closed(closing.Apply(new ConstructedType(declaring, declaring.TypeParametersList), interner: null));
    }

    internal static bool IsDeclaring(IMistType type, MemberType declaring)
    {
        return BodyEmitter.Unaliased(OptionalUnion.InnerType(type) ?? type) switch
        {
            ConstructedType constructed => ReferenceEquals(constructed.Definition, declaring)
                && constructed.TypeArguments.Count == declaring.TypeParametersList.Count
                && constructed.TypeArguments.Select((argument, ordinal) => ReferenceEquals(argument, declaring.TypeParametersList[ordinal])).All(same => same),
            var bare => ReferenceEquals(bare, declaring),
        };
    }
}

[Flags]
internal enum HiddenKinds
{
    None = 0,
    Factories = 1,
    Defaults = 2,
}