using System.Diagnostics.CodeAnalysis;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which public static members of a CLR type <see cref="OperatorProjector"/> turns into Mist operators
/// and conversions. The oracle is the C# declaration each fixture member was written as: the
/// compiler names <c>operator -(a)</c> <c>op_UnaryNegation</c> and <c>operator -(a, b)</c>
/// <c>op_Subtraction</c>, so each expected kind and arity is read off the declaration, never off the map.
/// </summary>
[Trait("Tier", "2")]
public sealed class OperatorProjectorDecisionTests
{
    [Fact]
    public void TheOperatorsAreExactlyTheClrOperatorsMistCanSpell_UnaryAndBinaryAlike()
    {
        var owner = Project<Operand>(out _);

        // Every operator Operand declares that Mist has a symbol for, by its C# token and arity.
        // &, |, ^, ~, <<, >>, ++, --, true, false and the Zero getter are special-name members too,
        // and Mist has no operator for any of them, so none may appear.
        string[] expected =
        [
            "Plus/2", "Minus/2", "Star/2", "Slash/2", "Modulo/2",
            "EqualEqual/2", "NotEqual/2",
            "LessThan/2", "GreaterThan/2", "LessThanOrEqual/2", "GreaterThanOrEqual/2",
            "Exclamation/1", "Minus/1", "Plus/1",
        ];

        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            owner.OperatorsList.Select(op => $"{op.Kind}/{op.ParametersList.Count}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnImplicitConversionStaysImplicitAndAnExplicitOneStaysExplicit()
    {
        var owner = Project<Operand>(out var built);

        Assert.Equal(2, owner.CastOperatorsList.Count);

        var widening = Assert.Single(owner.CastOperatorsList, cast => cast.IsImplicit);
        Assert.Same(built.Type("Int32"), widening.TargetType);
        Assert.Same(owner, widening.SourceParameter.Type);

        var narrowing = Assert.Single(owner.CastOperatorsList, cast => !cast.IsImplicit);
        Assert.Same(built.Type("Int64"), narrowing.TargetType);
        Assert.Same(owner, narrowing.SourceParameter.Type);
    }

    [Fact]
    public void AnOrdinaryStaticMethodNamedLikeAnOperatorIsNeitherAnOperatorNorAConversion()
    {
        // Every signature here resolves, so only the methods' not being operators keeps them out.
        var owner = Project<Lookalike>(out _);

        Assert.Empty(owner.OperatorsList);
        Assert.Empty(owner.CastOperatorsList);
    }

    [Fact]
    public void AnOperatorNamingAnUnprojectableTypeIsSkippedAndItsSiblingsAreKept()
    {
        var owner = Project<Guarded>(out _);

        // + returns, and - takes, a type no shell or well-known entry names; * resolves throughout.
        var kept = Assert.Single(owner.OperatorsList);
        Assert.Equal(OperatorKind.Star, kept.Kind);
    }

    [Fact]
    public void AConversionNamingAnUnprojectableTypeIsSkippedAndItsSiblingsAreKept()
    {
        var owner = Project<Guarded>(out var built);

        // One conversion targets, and one takes, a type no shell or well-known entry names; the
        // conversion to int resolves throughout.
        var kept = Assert.Single(owner.CastOperatorsList);
        Assert.Same(built.Type("Int32"), kept.TargetType);
    }

    private static StructType Project<T>(out HandBuiltModel built)
    {
        built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct(typeof(T).Name);
        var resolver = new AmbientTypeResolver(
            new Dictionary<string, DeclaredType> { [AmbientTypeResolver.BuildFQN(typeof(T))] = owner },
            new Dictionary<string, IMistType>
            {
                ["System.Int32"] = built.Type("Int32"),
                ["System.Int64"] = built.Type("Int64"),
                ["System.Boolean"] = built.Type("Boolean"),
            },
            built.Interner,
            new DiagnosticBag());

        OperatorProjector.Project(owner, typeof(T), resolver);
        return owner;
    }

    private readonly struct Operand(int value) : IEquatable<Operand>
    {
        public int Value { get; } = value;

        public static Operand Zero => default;

        public static Operand operator +(Operand left, Operand right)
        {
            return new(left.Value + right.Value);
        }

        public static Operand operator -(Operand left, Operand right)
        {
            return new(left.Value - right.Value);
        }

        public static Operand operator *(Operand left, Operand right)
        {
            return new(left.Value * right.Value);
        }

        public static Operand operator /(Operand left, Operand right)
        {
            return new(left.Value / right.Value);
        }

        public static Operand operator %(Operand left, Operand right)
        {
            return new(left.Value % right.Value);
        }

        public static bool operator ==(Operand left, Operand right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(Operand left, Operand right)
        {
            return !left.Equals(right);
        }

        public static bool operator <(Operand left, Operand right)
        {
            return left.Value < right.Value;
        }

        public static bool operator >(Operand left, Operand right)
        {
            return left.Value > right.Value;
        }

        public static bool operator <=(Operand left, Operand right)
        {
            return left.Value <= right.Value;
        }

        public static bool operator >=(Operand left, Operand right)
        {
            return left.Value >= right.Value;
        }

        public static bool operator !(Operand operand)
        {
            return operand.Value == 0;
        }

        public static Operand operator -(Operand operand)
        {
            return new(-operand.Value);
        }

        public static Operand operator +(Operand operand)
        {
            return operand;
        }

        public static Operand operator &(Operand left, Operand right)
        {
            return new(left.Value & right.Value);
        }

        public static Operand operator |(Operand left, Operand right)
        {
            return new(left.Value | right.Value);
        }

        public static Operand operator ^(Operand left, Operand right)
        {
            return new(left.Value ^ right.Value);
        }

        public static Operand operator ~(Operand operand)
        {
            return new(~operand.Value);
        }

        public static Operand operator <<(Operand operand, int count)
        {
            return new(operand.Value << count);
        }

        public static Operand operator >>(Operand operand, int count)
        {
            return new(operand.Value >> count);
        }

        public static Operand operator ++(Operand operand)
        {
            return new(operand.Value + 1);
        }

        public static Operand operator --(Operand operand)
        {
            return new(operand.Value - 1);
        }

        public static bool operator true(Operand operand)
        {
            return operand.Value != 0;
        }

        public static bool operator false(Operand operand)
        {
            return operand.Value == 0;
        }

        public static implicit operator int(Operand operand)
        {
            return operand.Value;
        }

        public static explicit operator long(Operand operand)
        {
            return operand.Value;
        }

        public bool Equals(Operand other)
        {
            return Value == other.Value;
        }

        public override bool Equals(object? obj)
        {
            return obj is Operand other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value;
        }
    }

    [SuppressMessage("Style", "IDE1006", Justification = "The names are the CLR operator names on purpose.")]
    private readonly struct Lookalike(int value)
    {
        public int Value { get; } = value;

        public static Lookalike op_Addition(Lookalike left, Lookalike right)
        {
            return new(left.Value + right.Value);
        }

        public static Lookalike op_UnaryNegation(Lookalike operand)
        {
            return new(-operand.Value);
        }

        public static bool op_LogicalNot(Lookalike operand)
        {
            return operand.Value == 0;
        }

        public static int op_Implicit(Lookalike operand)
        {
            return operand.Value;
        }

        public static long op_Explicit(Lookalike operand)
        {
            return operand.Value;
        }
    }

    private readonly struct Guarded(int value)
    {
        public int Value { get; } = value;

        public static Unregistered operator +(Guarded left, Guarded right)
        {
            return new(left.Value + right.Value);
        }

        public static Guarded operator -(Guarded left, Unregistered right)
        {
            return new(left.Value - right.Value);
        }

        public static Guarded operator *(Guarded left, Guarded right)
        {
            return new(left.Value * right.Value);
        }

        public static implicit operator Unregistered(Guarded operand)
        {
            return new(operand.Value);
        }

        public static explicit operator Guarded(Unregistered operand)
        {
            return new(operand.Value);
        }

        public static implicit operator int(Guarded operand)
        {
            return operand.Value;
        }
    }

    /// <summary>
    /// Deliberately absent from every resolver table, so naming it resolves to the error type.
    /// </summary>
    private sealed class Unregistered(int value)
    {
        public int Value { get; } = value;
    }
}