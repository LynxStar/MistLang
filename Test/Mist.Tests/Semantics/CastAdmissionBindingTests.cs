using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class CastAdmissionBindingTests
{
    [Theory]
    [InlineData("Priority? fromUnderlying = (Priority)x;", "Int32", "Priority", "Int32", "x")]
    [InlineData("Priority? fromConstant = (Priority)7;", "Int32", "Priority", "Int32", 7)]
    [InlineData("Priority? fromWidening = (Priority)b;", "Byte", "Priority", "Int32", "b")]
    [InlineData("Color? fromFittingConstant = (Color)1;", "Int32", "Color", "Byte", 1)]
    [InlineData("Priority? fromAnotherEnum = (Priority)Rival.One;", "Rival", "Priority", "Int32", "One")]
    [InlineData("Wide? fromAnEnumOverANarrowerBase = (Wide)priority;", "Priority", "Wide", "Int64", "priority")]
    [InlineData("Priority? fromDeclaredImplicit = (Priority)counter;", "Counter", "Priority", "Int32", "counter")]
    [InlineData("""Mixed? fromUnionConstituent = (Mixed)"x";""", "String", "Mixed", "mixed backing", "x")]
    [InlineData("Priority fromItself = (Priority)priority;", "Priority", "Priority", null, "priority")]
    public void EnumCastsRecordTheirLookupParameterAndOptionalResult(
        string statement, string operand, string target, string? parameter, object written)
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        f.Register(fixture.Type(target));
        var operandType = fixture.Type(operand);
        var rival = (EnumType)fixture.Type("Rival");
        var variant = Assert.Single(rival.MembersList);
        f.Register(rival);
        LocalVariable? local = null;
        if(operand == "Byte")
        {
            var narrowed = Bind(f, "byte b = 1;");
            var literal = Assert.IsType<LiteralExpression>(narrowed.Initializer);
            Assert.Same(operandType, narrowed.Local.Type);
            Assert.Same(fixture.Type("Int32"), literal.Type);
            Assert.Equal(1, literal.Value);
            local = narrowed.Local;
        }
        else if(written is string name && operand is not ("Rival" or "String"))
        {
            local = Declare(f, name, operandType);
        }

        var declaration = Bind(f, statement);
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);

        Assert.Same(fixture.Type(target), cast.TargetType);
        Assert.Same(cast.Type, declaration.Local.Type);
        Assert.Same(operandType, cast.Operand.Type);
        if(local is not null)
        {
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        }
        else if(operand == "Rival")
        {
            var member = Assert.IsType<MemberAccessExpression>(cast.Operand);
            Assert.Same(rival, Assert.IsType<TypeReferenceExpression>(member.Receiver).ReferencedType);
            Assert.Same(variant, Assert.IsType<EnumMemberResult>(member.Member).Member);
        }
        else
        {
            Assert.Equal(written, Assert.IsType<LiteralExpression>(cast.Operand).Value);
        }

        Assert.Null(cast.Operator);
        if(parameter is null)
        {
            Assert.Same(cast.TargetType, cast.Type);
            Assert.Null(cast.ParameterType);
        }
        else
        {
            Assert.Same(cast.TargetType, OptionalUnion.InnerType(cast.Type));
            Assert.Same(parameter == "mixed backing" ? ((EnumType)cast.TargetType).UnderlyingType : fixture.Type(parameter), cast.ParameterType);
        }
    }

    [Fact]
    public void CoalescingAnEnumLookupKeepsThePresentEnumAsItsResult()
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        var priority = (EnumType)fixture.Type("Priority");
        var integer = fixture.Type("Int32");
        var variant = new EnumMember("Low", false, HandBuiltModel.Literal(integer, 1));
        priority.MembersList.Add(variant);
        f.Register(priority);
        var source = Declare(f, "x", integer);
        var declaration = Bind(f, "Priority narrowedByCoalescing = (Priority)x ?? Priority.Low;");
        var coalescing = Assert.IsType<CoalesceExpression>(declaration.Initializer);
        var cast = Assert.IsType<CastExpression>(coalescing.Left);
        var fallback = Assert.IsType<MemberAccessExpression>(coalescing.Right);

        Assert.Same(priority, coalescing.Type);
        Assert.Same(priority, declaration.Local.Type);
        Assert.Same(priority, OptionalUnion.InnerType(cast.Type));
        Assert.Same(source, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        Assert.Same(variant, Assert.IsType<EnumMemberResult>(fallback.Member).Member);
    }

    [Theory]
    [InlineData("Feet throughADeclaredImplicit = (Feet)reading;", "Reading", "Feet", "Meters", "Meters", "reading")]
    [InlineData("Yards anImplicitOperatorCalledExplicitly = (Yards)reading;", "Reading", "Yards", "Meters", "Meters", "reading")]
    [InlineData("Fathoms throughADeclaredImplicitThenAWidening = (Fathoms)counter;", "Counter", "Fathoms", "Double", "Int32", "counter")]
    [InlineData("Fathoms throughAnEnumsBackingValue = (Fathoms)priority;", "Priority", "Fathoms", "Double", null, "priority")]
    [InlineData("Crate aFittingConstant = (Crate)2;", "Int32", "Crate", "Byte", null, 2)]
    [InlineData("Bin aFittingConstantAmongOperators = (Bin)2;", "Int32", "Bin", "Byte", null, 2)]
    [InlineData("long theOperatorAnsweringTheWrittenType = (long)tally;", "Tally", "Int64", "Tally", null, "tally")]
    public void ADeclaredCastRecordsTheSelectedClosedParameterAndOperandConversion(
        string statement, string operand, string target, string parameter, string? implicitResult, object written)
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        if(target != "Int64")
        {
            f.Register(fixture.Type(target));
        }

        var operandType = fixture.Type(operand);
        var local = written is string name ? Declare(f, name, operandType) : null;
        var declaration = Bind(f, statement);
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);
        var source = cast.Operand;

        Assert.Same(fixture.Type(target), cast.TargetType);
        Assert.Same(cast.Type, declaration.Local.Type);
        Assert.Same(fixture.Operator(operand, target, parameter), cast.Operator);
        Assert.Same(fixture.Type(parameter), cast.ParameterType);
        if(implicitResult is not null)
        {
            var converted = Assert.IsType<ImplicitConversionExpression>(source);
            Assert.Same(Assert.Single(((MemberType)operandType).CastOperatorsList), converted.Operator);
            Assert.Same(fixture.Type(implicitResult), converted.Type);
            source = converted.Operand;
        }

        Assert.Same(operandType, source.Type);
        if(local is not null)
        {
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(source).Local);
        }
        else
        {
            Assert.Equal(written, Assert.IsType<LiteralExpression>(source).Value);
        }
    }

    [Theory]
    [InlineData("ulong anIntConstantAnUnsignedLongHolds = (ulong)2;", "Int32", "UInt64", 2)]
    [InlineData("ulong aNonNegativeLongConstant = (ulong)2L;", "Int64", "UInt64", 2L)]
    [InlineData("SmallAdult aConstantTheRefinedBaseHolds = (SmallAdult)20;", "Int32", "SmallAdult", 20)]
    [InlineData("byte? aConstantAnOptionalsInnerTypeHolds = (byte?)2;", "Int32", "Byte?", 2)]
    [InlineData("byte aFittingConstant = (byte)2;", "Int32", "Byte", 2)]
    public void AConstantCastKeepsTheWrittenLiteralAndDestination(string statement, string operand, string target, object value)
    {
        var f = new BindingFragments();
        var fixture = new CastAdmissionModel(f.Built);
        f.Register(fixture.Type("UInt64"));
        var targetType = target == "SmallAdult" ? BindSmallAdultAlias(f) : fixture.Type(target);
        var declaration = Bind(f, statement);
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);
        var literal = Assert.IsType<LiteralExpression>(cast.Operand);

        Assert.Same(fixture.Type(operand), literal.Type);
        Assert.Equal(value, literal.Value);
        Assert.Same(targetType, cast.TargetType);
        Assert.Same(cast.Type, declaration.Local.Type);
        Assert.Null(cast.Operator);
    }

    private static RefinedType BindSmallAdultAlias(BindingFragments f)
    {
        var declaration = ParsedSyntax.Parse("type SmallAdult = byte >= 18;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias("SmallAdult", "Probe", f.Types, null, declaration);
        f.Register(alias);
        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);
        PredicateBinder.BindAll(f.Built.Model, f.Builder);

        var refined = Assert.IsType<RefinedType>(alias.AliasedType);
        Assert.Same(f.Built.Type("Byte"), refined.BaseType);
        var comparison = Assert.IsType<ComparisonPattern>(refined.Predicate);
        Assert.Equal(ComparisonKind.GreaterThanOrEqual, comparison.Kind);
        var bound = Assert.IsType<LiteralExpression>(comparison.Bound);
        Assert.Same(f.Built.Type("Int32"), bound.Type);
        Assert.Equal(18, bound.Value);
        return refined;
    }

    [Fact]
    public void AConstantCastRetainsUnaryNegationOverItsPositiveLiteral()
    {
        var f = new BindingFragments();
        var target = f.Built.Type("SByte");
        var integer = f.Built.Type("Int32");
        f.Register(target);
        var declaration = Bind(f, "sbyte aNegativeConstantASignedTypeHolds = (sbyte)-1;");
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);

        Assert.Same(target, cast.TargetType);
        Assert.Same(target, declaration.Local.Type);
        Assert.Null(cast.Operator);
        var negated = Assert.IsType<UnaryExpression>(cast.Operand);
        Assert.Equal(UnaryOperatorKind.Negate, negated.OperatorKind);
        Assert.Same(integer, negated.Type);
        var literal = Assert.IsType<LiteralExpression>(negated.Operand);
        Assert.Same(integer, literal.Type);
        Assert.Equal(1, literal.Value);
    }

    private static LocalVariable Declare(BindingFragments f, string name, IMistType type)
    {
        return Assert.IsType<LocalReferenceExpression>(f.Local(name, type)).Local;
    }

    private static LocalDeclarationStatement Bind(BindingFragments f, string statement)
    {
        var bound = StatementBinder.BindStatement(ParsedSyntax.Statement(statement), f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return Assert.IsType<LocalDeclarationStatement>(bound);
    }
}