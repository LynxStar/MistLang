using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FunctionTypeResolutionTests
{
    [Fact]
    public void TheLastTypeArgumentIsTheResultAndTheRestAreParameters()
    {
        var function = Assert.IsType<FunctionType>(TypeFragment().ResolveType("func<int, string, bool>"));

        Assert.Equal(
            ["Standard.Int32", "Standard.String"],
            function.ParameterTypes.Select(parameter => parameter.FullyQualifiedName));

        Assert.Equal("Standard.Boolean", function.ReturnType.FullyQualifiedName);
    }

    [Fact]
    public void ASoleTypeArgumentIsTheResultAndThereAreNoParameters()
    {
        var function = Assert.IsType<FunctionType>(TypeFragment().ResolveType("func<bool>"));

        Assert.Empty(function.ParameterTypes);
        Assert.Equal("Standard.Boolean", function.ReturnType.FullyQualifiedName);
    }

    [Fact]
    public void TwoSpellingsOfOneSignatureReachOneInternedType()
    {

        var f = TypeFragment();

        Assert.Same(f.ResolveType("func<int, bool>"), f.ResolveType("func<int, bool>"));
    }

    [Fact]
    public void AnArrayRankAfterAFunctionTypeMakesAnArrayOfFunctions()
    {
        var array = Assert.IsType<ConstructedType>(TypeFragment().ResolveType("func<int, bool>[]"));

        Assert.Equal("Standard.Array<,>", array.Definition.FullyQualifiedName);
        Assert.Equal("Standard.Boolean", Assert.IsType<FunctionType>(array.TypeArguments[0]).ReturnType.FullyQualifiedName);
    }

    [Fact]
    public void ASizedRankAfterAFunctionTypeCarriesItsLength()
    {
        var array = Assert.IsType<ConstructedType>(TypeFragment().ResolveType("func<int, bool>[2]"));

        Assert.Equal(2L, Assert.IsType<LiftedType>(array.TypeArguments[1]).Value);
    }

    [Fact]
    public void TheSuffixedSpellingAndTheParenthesizedOneReachOneInternedType()
    {

        var f = TypeFragment();

        Assert.Same(f.ResolveType("func<int, bool>[]"), f.ResolveType("(func<int, bool>)[]"));
    }

    [Fact]
    public void AnOptionalFunctionTypeIsTheUnionOfThatFunctionWithVoid()
    {
        var union = Assert.IsType<UnionType>(TypeFragment().ResolveType("func<int, bool>?"));

        Assert.Equal("Standard.Boolean", Assert.Single(union.Constituents.OfType<FunctionType>()).ReturnType.FullyQualifiedName);
        Assert.Contains(union.Constituents, constituent => constituent.FullyQualifiedName == "Standard.Void");
    }

    [Fact]
    public void BothSuffixesTogetherMakeTheArrayOptionalAndNotItsElement()
    {
        var union = Assert.IsType<UnionType>(TypeFragment().ResolveType("func<int, bool>[]?"));
        var array = Assert.Single(union.Constituents.OfType<ConstructedType>());

        Assert.Equal("Standard.Array<,>", array.Definition.FullyQualifiedName);
        _ = Assert.IsType<FunctionType>(array.TypeArguments[0]);
    }

    [Fact]
    public void AFunctionTypeAndATupleOfTheSameTypesAreNotTheSameType()
    {

        var f = TypeFragment();

        var function = Assert.IsType<FunctionType>(f.ResolveType("func<int, bool>"));
        var tuple = Assert.IsType<TupleType>(f.ResolveType("(int, bool)"));

        Assert.NotSame(function, tuple);
    }

    [Fact]
    public void CallingAFunctionTypedValueResultsInItsReturnType()
    {

        var f = InvocationFragment();

        var local = f.BindStatement<LocalDeclarationStatement>("var got = f(1);");

        Assert.Same(f.Built.Type("Boolean"), local.Local.Type);
    }

    [Fact]
    public void CallingWithTheWrongNumberOfArgumentsIsRefused()
    {

        var f = InvocationFragment();
        _ = PostfixBinder.BindPostfix(ParsedSyntax.Postfix("f(1, 2)"), f.Binding, f.Builder);

        AssertDiagnostic(f, "MIST0362", "(1, 2)");
    }

    [Fact]
    public void AnUntypedLambdaParameterIsTypedByTheTarget()
    {
        var lambda = LambdaIn("func<int, int> f = x => x;");

        Assert.Equal("Standard.Int32", Assert.Single(lambda.Parameters).Type.FullyQualifiedName);
    }

    [Fact]
    public void AnAnnotatedLambdaParameterStandsWithoutATarget()
    {
        var lambda = LambdaIn("var f = (int x) => x;");
        var function = Assert.IsType<FunctionType>(lambda.Type);

        Assert.Equal("Standard.Int32", function.ReturnType.FullyQualifiedName);
    }

    [Fact]
    public void AnUntypedLambdaParameterWithNoTargetIsRefused()
    {
        AssertBindingDiagnostic("var f = x => x;", "MIST0360", "x");
    }

    [Fact]
    public void ALambdaOfTheWrongArityForItsTargetIsRefused()
    {
        AssertBindingDiagnostic("func<int, int> f = (x, y) => x;", "MIST0359", "(x, y) => x");
    }

    [Fact]
    public void ABlockLambdasResultIsReadOffItsReturns()
    {
        var lambda = LambdaIn("var f = (int n) => { return \"text\"; };");
        var function = Assert.IsType<FunctionType>(lambda.Type);

        Assert.Equal("Standard.String", function.ReturnType.FullyQualifiedName);
    }

    [Fact]
    public void ABlockLambdaThatReturnsNothingIsVoid()
    {
        var lambda = LambdaIn("var f = (int n) => { var unused = n; };");
        var function = Assert.IsType<FunctionType>(lambda.Type);

        Assert.Equal(WellKnownTypes.Void.FullyQualifiedName, function.ReturnType.FullyQualifiedName);
    }

    [Fact]
    public void ABlockLambdaWhoseReturnsDisagreeIsRefused()
    {
        AssertBindingDiagnostic(
            """var f = (int n) => { if (n > 0) { return 1; } return "text"; };""", "MIST0361", null);
    }

    /// <summary>
    /// The parameters are the SAME locals the body's references resolve to, which is what makes capture
    /// by reference rather than by copy.
    /// </summary>
    [Fact]
    public void ALambdaBodyReadsTheVeryParameterTheLambdaDeclared()
    {
        var lambda = LambdaIn("func<int, int> f = x => x;");
        var read = Assert.IsType<LocalReferenceExpression>(lambda.Result);

        Assert.Same(Assert.Single(lambda.Parameters), read.Local);
    }

    [Fact]
    public void AStaticLambdaIsRecordedAsStatic()
    {
        Assert.True(LambdaIn("func<int, int> f = static x => x;").IsStatic);
        Assert.False(LambdaIn("func<int, int> f = x => x;").IsStatic);
    }

    [Fact]
    public void AMethodGroupConvertsToTheOverloadMatchingTheTarget()
    {
        var reference = FunctionReferenceIn("func<string, string> f = Overloaded.Pick;");

        Assert.Equal("Standard.String", Assert.Single(reference.Method.ParametersList).Type.FullyQualifiedName);
    }

    [Fact]
    public void AMethodGroupConvertsAgainstAVoidResult()
    {
        var reference = FunctionReferenceIn("func<string, void> f = Overloaded.Sink;");

        Assert.Equal("Sink", reference.Method.Name);
    }

    [Fact]
    public void AMethodGroupOfTheWrongArityDoesNotConvert()
    {
        AssertBindingDiagnostic("func<int, int> f = Overloaded.Add;", "MIST0387", null);
    }

    /// <summary>
    /// Identity per position and not assignability: an <c>int</c> parameter would WIDEN to a long at a
    /// call, but a delegate binds by exact signature, so the conversion is declined.
    /// </summary>
    [Fact]
    public void AMethodGroupWhoseParameterMerelyWidensDoesNotConvert()
    {
        AssertBindingDiagnostic("func<long, int> f = Overloaded.Pick;", "MIST0387", null);
    }

    [Theory]
    [InlineData("func<int, int> f = Overloaded.Echo;", "Echo", "Standard.Int32")]
    [InlineData("func<string, string> f = Overloaded.Echo;", "Echo", "Standard.String")]
    [InlineData("func<string, int, int> f = Overloaded.Turn;", "Turn", "Standard.String, Standard.Int32")]
    [InlineData("func<int, int, int> f = Overloaded.First;", "First", "Standard.Int32")]
    [InlineData("func<bool, string> f = keeper.With;", "With", "Standard.Boolean")]
    [InlineData("func<Pair<string, string>> f = Overloaded.Fresh;", "Fresh", "Standard.String")]
    public void AGenericMethodGroupTakesItsTypeArgumentsFromTheTarget(string statement, string method, string typeArguments)
    {
        var reference = FunctionReferenceIn(statement);

        Assert.Equal(method, reference.Method.Name);
        Assert.Equal(typeArguments, string.Join(", ", reference.TypeArguments.Select(argument => argument.FullyQualifiedName)));
    }

    [Theory]
    [InlineData("func<int, long, long> f = Overloaded.First;")]
    [InlineData("func<int | string, int> f = Overloaded.Either;")]
    [InlineData("func<int, string, int> f = Overloaded.Echo;")]
    public void AGenericMethodGroupTheTargetLeavesOpenOrPullsTwoWaysDoesNotConvert(string statement)
    {
        AssertBindingDiagnostic(statement, "MIST0387", null);
    }

    [Theory]
    [InlineData("func<int, string> f = Overloaded.Shown;", 0)]
    [InlineData("func<string, string> f = Overloaded.Shown;", 1)]
    public void AGenericMethodGroupYieldsToAPlainOverloadOfTheSameSignature(string statement, int typeParameters)
    {
        Assert.Equal(typeParameters, FunctionReferenceIn(statement).Method.TypeParametersList.Count);
    }

    [Theory]
    [InlineData("func<int, int> f = Overloaded.Echo<int>;", "Echo", "Standard.Int32")]
    [InlineData("func<int | string, int> f = Overloaded.Either<int, string>;", "Either", "Standard.Int32, Standard.String")]
    [InlineData("func<int | string, int> f = Overloaded.Either<string, int>;", "Either", "Standard.String, Standard.Int32")]
    [InlineData("func<bool, string> f = keeper.With<bool>;", "With", "Standard.Boolean")]
    public void AGenericMethodGroupTakesTheTypeArgumentsStatedAfterItsName(string statement, string method, string typeArguments)
    {
        var reference = FunctionReferenceIn(statement);

        Assert.Equal(method, reference.Method.Name);
        Assert.Equal(typeArguments, string.Join(", ", reference.TypeArguments.Select(argument => argument.FullyQualifiedName)));
    }

    [Fact]
    public void StatedTypeArgumentsChooseTheMethodOfThatArityOverAPlainOneOfTheSameSignature()
    {
        _ = Assert.Single(FunctionReferenceIn("func<int, string> f = Overloaded.Shown<int>;").Method.TypeParametersList);
    }

    [Theory]
    [InlineData("func<int, int> f = Overloaded.Echo<int, string>;", "MIST0387")]
    [InlineData("func<long, long> f = Overloaded.Echo<int>;", "MIST0387")]
    [InlineData("func<int, int> f = Overloaded.Pick<int>;", "MIST0387")]
    [InlineData("func<int, int> f = Overloaded.Counter<int>;", "MIST0388")]
    public void StatedTypeArgumentsNoMethodCanTakeAreRefused(string statement, string expected)
    {
        AssertBindingDiagnostic(statement, expected, null);
    }

    [Fact]
    public void AGenericTypeNamedWithItsArgumentsWhereAnExpressionEndsIsATypeLiteral()
    {
        var f = MethodFragment();
        var literal = Assert.IsType<TypeLiteralExpression>(
            f.BindStatement<LocalDeclarationStatement>("var named = Pair<int, string>;").Initializer);

        Assert.Equal("Probe.Pair<Int32, String>", literal.ReferencedType.FullyQualifiedName);
    }

    [Fact]
    public void AMethodGroupMatchesAPositionTypedByTheEnclosingTypesOwnParameter()
    {

        var f = MethodFragment();
        var keeper = Assert.IsType<ClassType>(Assert.IsType<ConstructedType>(f.ResolveType("Keeper<int>")).Definition);
        var k = Assert.Single(keeper.TypeParametersList);
        var kept = BindingFragments.Member(keeper, "Kept", k, k);
        _ = AddGenericMethod(keeper, "Self", 1, args => ([args[0]], args[0]), isStatic: false);
        _ = AddGenericMethod(keeper, "Both", 2,
            args => ([f.Built.Interner.GetOrCreateUnionType(args)], f.Built.Type("Int32")), isStatic: false);
        var scope = new BodyScope(new MethodScope(keeper.Scope));
        var binding = new BindingContext(scope, k);

        FunctionReferenceExpression bindReference(string statement)
        {
            var local = Assert.IsType<LocalDeclarationStatement>(
                StatementBinder.BindStatement(ParsedSyntax.Statement(statement), binding, f.Builder));
            return Assert.IsType<FunctionReferenceExpression>(local.Initializer);
        }

        Assert.Same(kept, bindReference("func<K, K> kept = Kept;").Method);
        Assert.Same(k, Assert.Single(bindReference("func<K, K> echoed = Overloaded.Echo;").TypeArguments));
        Assert.Same(k, Assert.Single(bindReference("func<K, K> own = Self<K>;").TypeArguments));
        Assert.Equal([f.Built.Type("Boolean"), f.Built.Type("String")],
            bindReference("func<bool | string, int> both = Both<bool, string>;").TypeArguments);
        Assert.DoesNotContain(f.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0387");
    }

    [Theory]
    [InlineData("func<long, long> f = Overloaded.Echo;")]
    [InlineData("var applied = Overloaded.Apply(Overloaded.Echo);")]
    public void AnInferredMethodGroupIsRecordedAsTheInstantiationItNames(string statement)
    {

        var f = MethodFragment();
        var overloaded = Assert.IsType<ClassType>(f.ResolveType("Overloaded"));
        var echo = overloaded.MethodsList.Single(method => method.Name == "Echo");
        _ = f.BindStatement<LocalDeclarationStatement>(statement);

        Assert.Contains(
            f.Built.Model.GenericCalls.All(),
            call => ReferenceEquals(call.Method, echo) && call.TypeArguments is [{ FullyQualifiedName: "Standard.Int64" }]);
    }

    /// <summary>
    /// The receiver's argument makes both a <c>Take(int?)</c>; the one fixed at the declaration is
    /// chosen as a call would choose it (method-overloading Requirement 3.12).
    /// </summary>
    [Fact]
    public void AMethodGroupOfACoincidingPairConvertsToTheFixedOverload()
    {
        var reference = ReferenceIn(LiftedFragment(), "func<int?, int> f = lifted.Take;");

        Assert.Equal("int | void", TypeDisplay.Mist(Assert.Single(reference.Method.ParametersList).Type));
    }

    [Fact]
    public void AMethodGroupConvertsToTheFillerAndNotTheSlotItAnswers()
    {
        var reference = ReferenceIn(LiftedFragment(), "func<string?, int> f = words.Take;");

        Assert.IsNotType<AbstractType>(reference.Method.DeclaringType);
    }

    [Fact]
    public void AMethodGroupNoPositionSeparatesIsAmbiguous()
    {
        var f = MethodFragment();
        _ = f.BindStatement<LocalDeclarationStatement>("func<int, int> f = pair.Take;");

        AssertDiagnostic(f, "MIST0389", null);
    }

    [Fact]
    public void AnInstanceMethodGroupKeepsItsReceiver()
    {
        var f = new BindingFragments();
        var doubler = f.DeclareClass("Doubler");
        var integer = f.Built.Type("Int32");
        var twice = BindingFragments.Member(doubler, "Twice", integer, integer);
        var receiver = Assert.IsType<LocalReferenceExpression>(f.Local("d", doubler));

        var reference = ReferenceIn(f, "func<int, int> f = d.Twice;");

        Assert.Same(twice, reference.Method);
        Assert.Same(receiver.Local, Assert.IsType<LocalReferenceExpression>(reference.Receiver).Local);

        Assert.NotNull(reference.Receiver);
        Assert.Equal("Twice", reference.Method.Name);
    }

    [Fact]
    public void AnAliasOverAFunctionTypeClosesBothItsParametersAndItsResult()
    {

        var f = TypeFragment();
        var alias = DeclareAlias(f, "Transform<,>", "public type Transform<TIn, TOut> = func<TIn, TOut>;");
        var input = alias.AddTypeParameter("TIn");
        var output = alias.AddTypeParameter("TOut");
        alias.AliasedType = f.Built.Interner.GetOrCreateFunctionType([input], output);

        var function = Assert.IsType<FunctionType>(f.ResolveType("Transform<int, string>"));

        Assert.Same(f.Built.Type("Int32"), Assert.Single(function.ParameterTypes));
        Assert.Same(f.Built.Type("String"), function.ReturnType);
    }

    [Fact]
    public void AnAliasOverAFunctionTypeReachesTheSameInternedTypeAsSpellingItOut()
    {

        var f = TypeFragment();
        var alias = DeclareAlias(f, "Predicate<>", "public type Predicate<T> = func<T, bool>;");
        var parameter = alias.AddTypeParameter("T");
        alias.AliasedType = f.Built.Interner.GetOrCreateFunctionType([parameter], f.Built.Type("Boolean"));

        Assert.Same(f.ResolveType("Predicate<int>"), f.ResolveType("func<int, bool>"));
    }

    [Fact]
    public void ANestedFunctionTypeCarriesAFunctionTypeAsItsResult()
    {
        var function = Assert.IsType<FunctionType>(TypeFragment().ResolveType("func<int, func<int, int>>"));
        var inner = Assert.IsType<FunctionType>(function.ReturnType);

        Assert.Equal("Standard.Int32", Assert.Single(inner.ParameterTypes).FullyQualifiedName);
    }

    private static BindingFragments TypeFragment()
    {
        var f = new BindingFragments();
        _ = f.DeclareArray();
        return f;
    }

    private static BindingFragments InvocationFragment()
    {
        var f = new BindingFragments();
        _ = f.Local("f", f.Built.Interner.GetOrCreateFunctionType([f.Built.Type("Int32")], f.Built.Type("Boolean")));
        return f;
    }

    private static TypeAlias DeclareAlias(BindingFragments f, string name, string text)
    {
        var alias = new TypeAlias(name, "Probe", f.Types, null,
            ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeAliasDeclaration));
        f.Register(alias);
        return alias;
    }

    private static LambdaExpression LambdaIn(string statement)
    {
        var f = new BindingFragments();
        return Assert.IsType<LambdaExpression>(f.BindStatement<LocalDeclarationStatement>(statement).Initializer);
    }

    private static FunctionReferenceExpression FunctionReferenceIn(string statement)
    {
        return ReferenceIn(MethodFragment(), statement);
    }

    private static FunctionReferenceExpression ReferenceIn(BindingFragments f, string statement)
    {
        return Assert.IsType<FunctionReferenceExpression>(f.BindStatement<LocalDeclarationStatement>(statement).Initializer);
    }

    private static void AssertBindingDiagnostic(string statement, string expected, string? at)
    {
        var f = MethodFragment();
        _ = f.BindStatement<LocalDeclarationStatement>(statement);
        AssertDiagnostic(f, expected, at);
    }

    private static void AssertDiagnostic(BindingFragments f, string expected, string? at)
    {
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray(),
            d => d.Severity == DiagnosticSeverity.Error && d.Number.Value == expected);
        if(at is not null)
        {
            var span = Assert.IsType<SourceRange>(diagnostic.Location);
            Assert.Equal(at, span.File.Text.Contents.Substring(span.Offset, span.Length));
        }
    }

    private static BindingFragments MethodFragment()
    {
        var f = new BindingFragments();
        var interner = f.Built.Interner;
        var integer = f.Built.Type("Int32");
        var longType = f.Built.Type("Int64");
        var text = f.Built.Type("String");
        var overloaded = f.DeclareClass("Overloaded");
        _ = AddMethod(overloaded, "Pick", [integer], integer);
        _ = AddMethod(overloaded, "Pick", [text], text);
        _ = AddMethod(overloaded, "Add", [integer, integer], integer);
        _ = AddMethod(overloaded, "Sink", [text], f.Built.Type("Void"));
        _ = AddGenericMethod(overloaded, "Echo", 1, args => ([args[0]], args[0]));
        _ = AddGenericMethod(overloaded, "Turn", 2, args => ([args[0], args[1]], args[1]));
        _ = AddGenericMethod(overloaded, "First", 1, args => ([args[0], args[0]], args[0]));
        _ = AddGenericMethod(overloaded, "Either", 2, args => ([interner.GetOrCreateUnionType(args)], integer));
        _ = AddMethod(overloaded, "Shown", [integer], text);
        _ = AddGenericMethod(overloaded, "Shown", 1, args => ([args[0]], text));
        _ = AddMethod(overloaded, "Apply", [interner.GetOrCreateFunctionType([longType], longType)], integer);
        _ = AddMethod(overloaded, "Apply", [interner.GetOrCreateFunctionType([text, text], text)], integer);
        overloaded.FieldsList.Add(new Field("Counter", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = overloaded,
        });

        var keeper = f.DeclareClass("Keeper<>");
        _ = keeper.AddTypeParameter("K");
        _ = AddGenericMethod(keeper, "With", 1, args => ([args[0]], text), isStatic: false);
        _ = f.Local("keeper", interner.GetOrCreateConstructedType(keeper, [integer]));

        var pair = f.DeclareClass("Pair<,>");
        var left = pair.AddTypeParameter("A");
        var right = pair.AddTypeParameter("B");
        _ = AddMethod(pair, "Take", [left], integer, isStatic: false);
        _ = AddMethod(pair, "Take", [right], integer, isStatic: false);
        _ = AddGenericMethod(overloaded, "Fresh", 1, args => ([], interner.GetOrCreateConstructedType(pair, [args[0], args[0]])));
        _ = f.Local("pair", interner.GetOrCreateConstructedType(pair, [integer, integer]));
        return f;
    }

    private static BindingFragments LiftedFragment()
    {
        var f = new BindingFragments();
        var interner = f.Built.Interner;
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var nothing = f.Built.Type("Void");
        var contract = new AbstractType("ITaker<>", "Probe", f.Types, null, null);
        var slot = contract.AddTypeParameter("K");
        _ = AddMethod(contract, "Take", [interner.GetOrCreateUnionType([slot, nothing])], integer, isStatic: false);
        var lifted = f.DeclareClass("Lifted<>");
        var k = lifted.AddTypeParameter("K");
        lifted.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(contract, [k]));
        _ = AddMethod(lifted, "Take", [interner.GetOrCreateUnionType([k, nothing])], integer, isStatic: false);
        _ = AddMethod(lifted, "Take", [interner.GetOrCreateUnionType([integer, nothing])], integer, isStatic: false);
        _ = f.Local("lifted", interner.GetOrCreateConstructedType(lifted, [integer]));
        _ = f.Local("words", interner.GetOrCreateConstructedType(lifted, [text]));
        return f;
    }

    private static Method AddMethod(MemberType owner, string name, IReadOnlyList<IMistType> parameters, IMistType result, bool isStatic = true)
    {
        var method = new Method(name, result, parameters.Select((p, i) => new Parameter($"p{i}", p)).ToList(),
            DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope) { IsStatic = isStatic },
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Method AddGenericMethod(
        MemberType owner, string name, int arity, Func<IMistType[], (IMistType[] Parameters, IMistType Result)> shape, bool isStatic = true)
    {
        var scope = new MethodScope(owner.Scope) { IsStatic = isStatic };
        var parameters = Enumerable.Range(0, arity).Select(i => new TypeParameter($"T{i}", i, scope, null)).ToList();
        var (inputs, result) = shape([.. parameters]);
        var method = new Method(name, result, inputs.Select((p, i) => new Parameter($"p{i}", p)).ToList(),
            DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = scope,
        };
        method.TypeParametersList.AddRange(parameters);
        owner.MethodsList.Add(method);
        return method;
    }
}