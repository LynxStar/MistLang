using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed partial class TypeParameterConstructionBindingTests
{
    [Theory]
    [InlineData("none", "", "none")]
    [InlineData("class", "", "none")]
    [InlineData("none", "String", "none")]
    [InlineData("new()", "String", "new()")]
    [InlineData("new(Int32)", "", "new(int)")]
    [InlineData("new(Int32)", "String", "new(int)")]
    [InlineData("new(Int32)", "Int32,Int32", "new(int)")]
    [InlineData("new() new(Int32) new(Boolean)", "String", "new(), new(int), new(bool)")]
    [InlineData("struct", "Int32", "new()")]
    [InlineData("struct new(Int32)", "String", "new(), new(int)")]
    public void AConstructionNoConstraintPromises_IsRefusedAtTheExpression(string constraints, string arguments, string available)
    {
        var f = new BindingFragments();
        _ = Parameter(f, constraints);

        var error = Assert.IsType<ErrorExpression>(Construct(f, arguments));

        Assert.True(error.IsReported);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0699", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.StartsWith("No constructor constraint on type parameter 'T' matches arguments '(", diagnostic.Message, StringComparison.Ordinal);
        Assert.EndsWith($"Available constructor constraints: {available}.", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new()", "")]
    [InlineData("class new()", "")]
    [InlineData("struct", "")]
    [InlineData("stampable", "")]
    [InlineData("new(Int32)", "Int32")]
    [InlineData("new(Int64)", "Int32")]
    [InlineData("new(String) new(Int64)", "Int32")]
    [InlineData("new(Int32) new(Int32,String)", "Int32,String")]
    public void AConstructionAConstraintPromises_IsAdmittedNamingNoConstructor(string constraints, string arguments)
    {
        var f = new BindingFragments();
        var parameter = Parameter(f, constraints);

        var creation = Assert.IsType<NewExpression>(Construct(f, arguments));

        Assert.Same(parameter, creation.Type);
        Assert.Null(creation.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnIntegerLiteralThatFitsTheSignature_IsAdmitted()
    {
        var f = new BindingFragments();
        _ = Parameter(f, "new(Byte)");

        _ = Assert.IsType<NewExpression>(Construct(f, Number("5")));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("pair array", "long pair array", "(long, int)[1]")]
    [InlineData("pair array", "string|long pair array", "(long, int)[1]")]
    [InlineData("pair array", "double pair array|long pair array", "(long, int)[1]")]
    [InlineData("pair array lambda", "long pair array function", "func<int, (long, int)[]>")]
    [InlineData("pair array tuple", "long pair array tuple", "((long, int)[], int)")]
    [InlineData("lambda", "string or long function", "func<int, long>")]
    [InlineData("lambda array", "cat or string function array", "func<int, Cat | string>[1]")]
    [InlineData("array", "cat or string array", "Cat | string[1]")]
    [InlineData("text literal", "regex", "regex")]
    public void AnArgumentThatFitsOnlyWhenTargeted_IsBoundAgainstTheSignatureThatTakesIt(string argument, string signatures, string type)
    {
        AssertArguments(argument, signatures, type);
    }

    [Theory]
    [InlineData("none", 0)]
    [InlineData("none", 1)]
    [InlineData("empty", 0)]
    [InlineData("empty", 1)]
    public void AnEmptySpread_LeavesEachArgumentItsOwnExpressionToBindAgain(string spread, int position)
    {
        var f = new BindingFragments();
        Declare(f, "long pair array");
        f.Scope.DeclareLocalFunction(BindingFragments.At<LocalFunctionDeclarationNode>(), f.Function("none", new TupleType([])), f.Diagnostics);
        _ = f.Local("empty", new TupleType([]));
        var written = Targets("pair array").ToList();
        written.Insert(position, spread == "none"
            ? BindingFragments.Expression(BindingFragments.Identifier("none"), new InvocationSuffixPostfixSuffixNode(), new SpreadSuffixPostfixSuffixNode())
            : BindingFragments.Expression(BindingFragments.Identifier("empty"), new SpreadSuffixPostfixSuffixNode()));

        var creation = Assert.IsType<NewExpression>(Construct(f, [.. written]));

        Assert.Equal("(long, int)[1]", TypeDisplay.Mist(Assert.Single(creation.Arguments).Type));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("lambda", "long function", "func<int, long>")]
    [InlineData("lambda", "long function|long", "func<int, long>")]
    [InlineData("array", "animal array", "Animal[1]")]
    [InlineData("array", "string|animal array", "Animal[1]")]
    [InlineData("array", "root array|animal array", "Animal[1]")]
    [InlineData("array lambda", "animal array function|void function", "func<int, Animal[]>")]
    [InlineData("switch", "byte", "byte")]
    [InlineData("tuple", "tuple", "(Animal[], int)")]
    public void AnArgumentNeedingATarget_IsBoundToTheProvenSignature(string argument, string signatures, string type)
    {
        AssertArguments(argument, signatures, type);
    }

    [Theory]
    [InlineData("lambda", "text function")]
    [InlineData("lambda", "long")]
    [InlineData("array", "animal array")]
    [InlineData("array", "byte array|animal array")]
    [InlineData("tuple", "tuple")]
    [InlineData("switch", "string")]
    public void AnArgumentWhosePartsDoNotFitTheTarget_IsRefusedAtTheExpression(string argument, string signatures)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targeted(argument, "text")));

        Assert.Equal("MIST0699", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void ASwitchArmOutsideTheTargetsRange_IsRefusedAtTheExpression()
    {
        var f = new BindingFragments();
        Declare(f, "byte");

        _ = Assert.IsType<ErrorExpression>(Construct(f, Selection("1", "300")));

        Assert.Equal("MIST0699", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("pair array lambda", "long pair array function|void function", "func<int, (long, int)[]>")]
    [InlineData("pair array lambda", "void function|long pair array function", "func<int, (long, int)[]>")]
    [InlineData("pair array tuple", "long pair array tuple|double pair array tuple", "((long, int)[], int)")]
    [InlineData("pair array,lambda", "long pair array,void function|long pair array,long function", "(long, int)[1];func<int, long>")]
    [InlineData("pair array,switch", "long pair array,byte|long pair array,int", "(long, int)[1];int")]
    [InlineData("pair array,cat", "long pair array,pet|double pair array,fur", "(long, int)[1];Cat")]
    [InlineData("pair array,cat", "long pair array,animal|ulong pair array,root", "(long, int)[1];Cat")]
    [InlineData("pair array", "long pair array|long pair array", "(long, int)[1]")]
    public void AnArrayBesideSeveralFittingSignatures_IsBoundToTheMoreSpecificTarget(string arguments, string signatures, string types)
    {
        AssertArguments(arguments, signatures, types);
    }

    [Theory]
    [InlineData("number,lambda", "byte,long function|long,long function", "int;func<int, long>")]
    [InlineData("number,lambda", "optional byte,long function|optional long,long function", "int;func<int, long>")]
    [InlineData("number tuple,lambda", "byte pair,long function|long pair,long function", "(int, int);func<int, long>")]
    [InlineData("number,pair array", "byte,long pair array|long,long pair array", "int;(long, int)[1]")]
    [InlineData("number,pair array", "long,long pair array|byte,long pair array", "int;(long, int)[1]")]
    [InlineData("negative,pair array", "sbyte,long pair array|long,long pair array", "int;(long, int)[1]")]
    [InlineData("long number,pair array", "ulong,long pair array|double,long pair array", "long;(long, int)[1]")]
    [InlineData("number,pair array", "optional byte,long pair array|optional long,long pair array", "int;(long, int)[1]")]
    [InlineData("number tuple,pair array", "byte pair,long pair array|long pair,long pair array", "(int, int);(long, int)[1]")]
    public void ALiteralKeepsItsOwnTypeBesideARetargetedArgument(string arguments, string signatures, string types)
    {
        AssertArguments(arguments, signatures, types);
    }

    [Theory]
    [InlineData("cat function", "optional cat function", "cat function")]
    [InlineData("optional cat taker", "cat taker", "optional cat taker")]
    [InlineData("optional cat lambda", "cat taker", "optional cat taker")]
    [InlineData("box", "optional box", "box")]
    [InlineData("crate", "optional box", "crate")]
    [InlineData("box array", "optional box array", "box array")]
    [InlineData("box pair", "optional box pair", "box pair")]
    [InlineData("box parameter", "optional box", "object")]
    [InlineData("task", "void task", "task")]
    [InlineData("unknown box", "box", "unknown box")]
    [InlineData("pointer", "long", "object")]
    [InlineData("box pair", "read list", "box pair")]
    [InlineData("box pair", "value type", "box pair")]
    [InlineData("struct parameter", "value type", "object")]
    [InlineData("optional struct parameter", "value type", "object")]
    [InlineData("color", "value type", "color")]
    [InlineData("color", "read list", "color")]
    [InlineData("tag parameter", "long", "object")]
    [InlineData("chained tag parameter", "long", "object")]
    [InlineData("written pair", "int pair", "object")]
    [InlineData("int pair", "written pair", "object")]
    [InlineData("written pair", "long pair", "object")]
    [InlineData("written pair box", "int pair box", "object")]
    [InlineData("int pair function", "written pair function", "object")]
    [InlineData("written octet", "octet", "object")]
    [InlineData("nullable int box", "optional int box", "object")]
    [InlineData("nullable int", "optional long", "object")]
    [InlineData("nullable int", "nullable long", "object")]
    [InlineData("number tuple", "written byte pair", "object")]
    [InlineData("number", "nullable byte", "object")]
    [InlineData("number tuple", "nullable byte pair", "object")]
    [InlineData("unknown member", "int", "optional unknown")]
    [InlineData("unknown optional member", "int", "optional unknown")]
    [InlineData("call given unknown box", "int", "optional unknown")]
    [InlineData("call given unknown member", "int", "optional unknown")]
    [InlineData("coalesced unknown member", "int", "optional unknown")]
    public void APossibleConversionCannotDisplaceAProvenSignature(string argument, string unproven, string proven)
    {
        var creation = Create($"{argument},text literal", $"{unproven},string|{proven},regex");

        Assert.NotNull(creation.ParameterTypes);
        Assert.Equal("regex", TypeDisplay.Mist(creation.ParameterTypes[1]));
        Assert.Equal("regex", TypeDisplay.Mist(creation.Arguments[1].Type));
    }

    [Theory]
    [InlineData("box", "read list", "box")]
    [InlineData("box", "crate", "box")]
    [InlineData("box", "value type", "box")]
    [InlineData("optional int box", "int box", "optional int box")]
    [InlineData("class parameter", "value type", "object")]
    [InlineData("own enum cast", "byte", "long")]
    [InlineData("color function", "object function", "color function")]
    [InlineData("array variable", "box", "cat array")]
    [InlineData("buffer of three", "buffer of four", "buffer of three")]
    [InlineData("tag parameter", "box", "object")]
    [InlineData("circular parameter", "box", "object")]
    [InlineData("nullable int", "box", "object")]
    [InlineData("written pair", "octet", "object")]
    [InlineData("call given cat", "int", "optional unknown")]
    public void AConversionTheEmittedTypesRuleOut_BindsTheLiteralAgain(string argument, string impossible, string proven)
    {
        var creation = Create($"{argument},text literal", $"{impossible},string|{proven},regex");

        Assert.Equal("regex", TypeDisplay.Mist(creation.Arguments[1].Type));
    }

    [Theory]
    [InlineData("enum cast,array", "byte,cat array|long,animal array", "int;Animal[1]")]
    [InlineData("enum cast,array", "long,animal array|byte,cat array", "int;Animal[1]")]
    [InlineData("sum tuple,array", "byte pair,cat array|long pair,animal array", "(int, int);Cat[1]")]
    [InlineData("default tuple,array", "byte pair,cat array|long pair,animal array", "(int, int);Animal[1]")]
    [InlineData("enum cast,pair array", "byte,int pair array|long,long pair array", "int;(long, int)[1]")]
    [InlineData("sum tuple,pair array", "byte pair,int pair array|long pair,long pair array", "(int, int);(int, int)[1]")]
    [InlineData("number,array", "string,cat array|long,animal array", "int;Animal[1]")]
    [InlineData("array lambda,number", "cat array function,string|animal array function,long", "func<int, Animal[]>;int")]
    public void AnArrayTakesItsElementTypeFromTheWinningConstraint(string arguments, string signatures, string types)
    {
        AssertArguments(arguments, signatures, types);
    }

    [Theory]
    [InlineData("void,lambda", "optional cat,long function|optional object,long function")]
    [InlineData("void,lambda", "optional object,long function|optional cat,long function")]
    [InlineData("void,array", "optional cat,cat array|optional object,animal array")]
    [InlineData("void,array", "optional string,animal array|optional object,animal array")]
    public void AVoidRetargetedToAnOptionalIsAbsence(string arguments, string signatures)
    {
        var creation = Create(arguments, signatures);

        Assert.NotNull(creation.ParameterTypes);
        Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(creation.Arguments[0]).Reading);
    }

    [Fact]
    public void AVoidNoConstraintTakesAsATypeLiteral_IsReadAsAbsence()
    {
        var creation = Create("void,lambda", "optional cat,long function");

        Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(creation.Arguments[0]).Reading);
    }

    [Theory]
    [InlineData("list,lambda", "read list,long function|sequence,long function", "List;func<int, long>")]
    [InlineData("list,pair array", "read list,long pair array|sequence,long pair array", "List;(long, int)[1]")]
    [InlineData("list,pair array", "read list,long pair array|sequence,double pair array", "List;(double, int)[1]")]
    [InlineData("list,pair array", "sequence,double pair array|read list,long pair array", "List;(double, int)[1]")]
    [InlineData("array,pair array", "read list,double pair array|animal array,long pair array", "Animal[1];(long, int)[1]")]
    [InlineData("array variable,pair array", "animal array,long pair array|object,double pair array", "Cat[];(double, int)[1]")]
    [InlineData("sum,pair array", "byte,long pair array|long,double pair array", "int;(long, int)[1]")]
    [InlineData("default,pair array", "byte,long pair array|long,double pair array", "int;(double, int)[1]")]
    [InlineData("enum cast,pair array", "byte,long pair array|long,double pair array", "int;(double, int)[1]")]
    [InlineData("sum tuple,pair array", "byte pair,long pair array|long pair,double pair array", "(int, int);(long, int)[1]")]
    [InlineData("array variable,pair array", "array bag,long pair array|object,double pair array", "Cat[];(double, int)[1]")]
    [InlineData("array variable,pair array", "optional array bag,long pair array|object,double pair array", "Cat[];(double, int)[1]")]
    [InlineData("sum,pair array", "byte bag,long pair array|object,double pair array", "int;(long, int)[1]")]
    public void OnlyProvenArgumentsContributeToRanking(string arguments, string signatures, string types)
    {
        AssertArguments(arguments, signatures, types);
    }

    [Theory]
    [InlineData("list,pair array", "string,double pair array|sequence,long pair array")]
    [InlineData("cat,pair array", "read list,double pair array|animal,long pair array")]
    [InlineData("list,pair array", "array bag,double pair array|sequence,long pair array")]
    [InlineData("sum,pair array", "byte,double pair array|int,long pair array")]
    public void AConstraintThatCannotWin_DoesNotCountAgainstTheProvenOne(string arguments, string signatures)
    {
        Assert.Equal("(long, int)[1]", TypeDisplay.Mist(Create(arguments, signatures).Arguments[1].Type));
    }

    [Fact]
    public void ADirectMatchRecordsTheSignature()
    {
        var f = new BindingFragments();
        Declare(f, "long");

        Assert.NotNull(Assert.IsType<NewExpression>(Construct(f, Targets("number"))).ParameterTypes);
    }

    [Theory]
    [InlineData("long,regex|object,regex")]
    [InlineData("object,regex|long,regex")]
    public void TheProvenConstraintWinsInEitherDeclarationOrder(string signatures)
    {
        var creation = Create("pointer,text literal", signatures);

        Assert.Equal("System.Object", creation.ParameterTypes![0].FullyQualifiedName);
        Assert.Equal("regex", TypeDisplay.Mist(creation.Arguments[1].Type));
    }

    [Fact]
    public void AConstraintCanWidenAClassArgumentToUnknown()
    {
        var creation = Create("int box", "unknown box");

        Assert.Same(UnknownType.Instance, Assert.Single(Assert.IsType<ConstructedType>(Assert.Single(creation.ParameterTypes!)).TypeArguments));
    }

    [Theory]
    [InlineData("pointer", "long")]
    [InlineData("list", "read list")]
    [InlineData("default", "byte")]
    [InlineData("array variable", "array bag")]
    public void AnUnprovenSoleConstraintIsRefusedAtTheExpression(string argument, string signature)
    {
        var f = new BindingFragments();
        Declare(f, signature);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targets(argument)));

        Assert.Equal("MIST0699", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("pair array,switch", "long pair array,byte|long pair array,sbyte")]
    [InlineData("pair array,switch", "long pair array,optional byte|long pair array,optional sbyte")]
    [InlineData("pair array,switch", "long pair array,optional byte|long pair array,sbyte")]
    [InlineData("pair array,number lambda", "long pair array,optional ulong function|long pair array,optional long function")]
    [InlineData("cat,array", "optional cat,animal array|cat,root array")]
    [InlineData("array", "animal array|pet array")]
    [InlineData("array,cat", "animal array,pet|animal array,fur")]
    [InlineData("array,cat", "animal array,root|root array,cat")]
    [InlineData("array lambda", "animal array function|pet array function")]
    [InlineData("tuple", "tuple|signed tuple")]
    [InlineData("pair array", "long pair array|ulong pair array")]
    [InlineData("array,switch", "cat items,byte|animal array,byte")]
    public void EquallyGoodTargetedSignaturesAreAmbiguous(string arguments, string signatures)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targets(arguments)));

        Assert.Equal("MIST0386", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AnArgumentThatAlreadyFailed_OwnsTheOnlyComplaint()
    {
        var f = new BindingFragments();
        _ = Parameter(f, "new()");
        _ = f.Local("broken", f.Built.Type("Int32"), failed: true);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Value("broken")));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AClauseAlreadyRefusedAtItsDeclaration_OwnsTheOnlyComplaint()
    {
        var f = new BindingFragments();
        Parameter(f, "none").HasInvalidConstraints = true;

        _ = Assert.IsType<NewExpression>(Construct(f, ""));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static void AssertArguments(string arguments, string signatures, string types)
    {
        var creation = Create(arguments, signatures);

        Assert.NotNull(creation.ParameterTypes);
        Assert.Null(creation.Constructor);
        Assert.Equal(types, string.Join(';', creation.Arguments.Select(argument => TypeDisplay.Mist(argument.Type))));
    }

    private static NewExpression Create(string arguments, string signatures)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        var creation = Assert.IsType<NewExpression>(Construct(f, Targets(arguments)));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return creation;
    }
}