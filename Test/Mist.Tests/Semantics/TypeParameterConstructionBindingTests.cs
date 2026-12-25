using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterConstructionBindingTests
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
    [InlineData("lambda", "long function", "func<int, int>")]
    [InlineData("lambda", "long function|long", "func<int, int>")]
    [InlineData("array", "animal array", "Cat[1]")]
    [InlineData("array", "string|animal array", "Cat[1]")]
    [InlineData("array", "root array|animal array", "Cat[1]")]
    [InlineData("array lambda", "animal array function|void function", "func<int, Cat[1]>")]
    [InlineData("switch", "byte", "int")]
    [InlineData("tuple", "tuple", "(Cat[1], int)")]
    public void AnArgumentCSharpTakesAsWritten_IsNotBoundAgain(string argument, string signatures, string type)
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
    [InlineData("pair array,switch", "long pair array,byte|long pair array,sbyte", "(long, int)[1];sbyte")]
    [InlineData("pair array,switch", "long pair array,byte|long pair array,int", "(long, int)[1];int")]
    [InlineData("pair array,cat", "long pair array,pet|double pair array,fur", "(long, int)[1];Cat")]
    [InlineData("pair array,cat", "long pair array,animal|ulong pair array,root", "(long, int)[1];Cat")]
    [InlineData("pair array", "long pair array|long pair array", "(long, int)[1]")]
    [InlineData("pair array,switch", "long pair array,optional byte|long pair array,optional sbyte", "(long, int)[1];sbyte | void")]
    [InlineData("pair array,switch", "long pair array,optional byte|long pair array,sbyte", "(long, int)[1];sbyte")]
    [InlineData("pair array,number lambda", "long pair array,optional ulong function|long pair array,optional long function", "(long, int)[1];func<int, long | void>")]
    public void AnArrayBesideSeveralFittingSignatures_IsBoundAgainstTheOneCSharpPrefers(string arguments, string signatures, string types)
    {
        AssertArguments(arguments, signatures, types);
    }

    [Theory]
    [InlineData("number,lambda", "byte,long function|long,long function", "int;func<int, int>")]
    [InlineData("number,lambda", "optional byte,long function|optional long,long function", "int;func<int, int>")]
    [InlineData("number tuple,lambda", "byte pair,long function|long pair,long function", "(int, int);func<int, int>")]
    [InlineData("number,pair array", "byte,long pair array|long,long pair array", "int;(long, int)[1]")]
    [InlineData("number,pair array", "long,long pair array|byte,long pair array", "int;(long, int)[1]")]
    [InlineData("negative,pair array", "sbyte,long pair array|long,long pair array", "int;(long, int)[1]")]
    [InlineData("long number,pair array", "ulong,long pair array|double,long pair array", "long;(long, int)[1]")]
    [InlineData("number,pair array", "optional byte,long pair array|optional long,long pair array", "int;(long, int)[1]")]
    [InlineData("number tuple,pair array", "byte pair,long pair array|long pair,long pair array", "(int, int);(long, int)[1]")]
    public void ALiteralBesideAnotherArgument_KeepsItsTypeAndLeavesTheChoiceToCSharp(string arguments, string signatures, string types)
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
    public void AConversionOnlyTheEmittedTypeShows_LeavesTheLiteralBesideItAsWritten(string argument, string unproven, string proven)
    {
        var creation = Create($"{argument},text literal", $"{unproven},string|{proven},regex");

        Assert.True(creation.IsLeftToCSharp);
        Assert.Equal("string", TypeDisplay.Mist(creation.Arguments[1].Type));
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

    [Fact]
    public void AnOptionalReferenceBesideItsRequiredForm_DoesNotOutrankIt()
    {
        AssertArguments("cat,array", "optional cat,animal array|cat,root array", "Cat;Cat[1]");
    }

    [Theory]
    [InlineData("enum cast,array", "byte,cat array|long,animal array", "int;Cat[1]")]
    [InlineData("enum cast,array", "long,animal array|byte,cat array", "int;Cat[1]")]
    [InlineData("sum tuple,array", "byte pair,cat array|long pair,animal array", "(int, int);Cat[1]")]
    [InlineData("default tuple,array", "byte pair,cat array|long pair,animal array", "(int, int);Cat[1]")]
    [InlineData("enum cast,pair array", "byte,int pair array|long,long pair array", "int;(int, int)[1]")]
    [InlineData("sum tuple,pair array", "byte pair,int pair array|long pair,long pair array", "(int, int);(int, int)[1]")]
    [InlineData("number,array", "string,cat array|long,animal array", "int;Cat[1]")]
    [InlineData("array lambda,number", "cat array function,string|animal array function,long", "func<int, Cat[1]>;int")]
    public void AnArrayCSharpTakesAsWritten_KeepsItsElementTypeWhicheverConstraintMistRulesOut(string arguments, string signatures, string types)
    {
        AssertArguments(arguments, signatures, types);
    }

    [Theory]
    [InlineData("void,lambda", "optional cat,long function|optional object,long function")]
    [InlineData("void,lambda", "optional object,long function|optional cat,long function")]
    [InlineData("void,array", "optional cat,cat array|optional object,animal array")]
    [InlineData("void,array", "optional string,animal array|optional object,animal array")]
    public void AVoidThatFitsAsATypeLiteral_IsNotReadAgainAsAbsence(string arguments, string signatures)
    {
        var creation = Create(arguments, signatures);

        Assert.True(creation.IsLeftToCSharp);
        _ = Assert.IsType<TypeLiteralExpression>(creation.Arguments[0]);
    }

    [Fact]
    public void AVoidNoConstraintTakesAsATypeLiteral_IsReadAsAbsence()
    {
        var creation = Create("void,lambda", "optional cat,long function");

        Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(creation.Arguments[0]).Reading);
    }

    [Theory]
    [InlineData("list,lambda", "read list,long function|sequence,long function", "List;func<int, int>")]
    [InlineData("list,pair array", "read list,long pair array|sequence,long pair array", "List;(long, int)[1]")]
    [InlineData("list,pair array", "read list,long pair array|sequence,double pair array", "List;(int, int)[1]")]
    [InlineData("list,pair array", "sequence,double pair array|read list,long pair array", "List;(int, int)[1]")]
    [InlineData("array,pair array", "read list,double pair array|animal array,long pair array", "Cat[1];(int, int)[1]")]
    [InlineData("array variable,pair array", "animal array,long pair array|object,double pair array", "Cat[];(int, int)[1]")]
    [InlineData("sum,pair array", "byte,long pair array|long,double pair array", "int;(int, int)[1]")]
    [InlineData("default,pair array", "byte,long pair array|long,double pair array", "int;(int, int)[1]")]
    [InlineData("enum cast,pair array", "byte,long pair array|long,double pair array", "int;(int, int)[1]")]
    [InlineData("sum tuple,pair array", "byte pair,long pair array|long pair,double pair array", "(int, int);(int, int)[1]")]
    [InlineData("array variable,pair array", "array bag,long pair array|object,double pair array", "Cat[];(int, int)[1]")]
    [InlineData("array variable,pair array", "optional array bag,long pair array|object,double pair array", "Cat[];(int, int)[1]")]
    [InlineData("sum,pair array", "byte bag,long pair array|object,double pair array", "int;(int, int)[1]")]
    public void AConstraintOnlyCSharpCanTellTakesTheArguments_CountsAgainstTheProvenOne(string arguments, string signatures, string types)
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
    public void AConstructionWhoseArgumentsFitAsTheyStand_IsNotLeftToCSharp()
    {
        var f = new BindingFragments();
        Declare(f, "long");

        Assert.False(Assert.IsType<NewExpression>(Construct(f, Targets("number"))).IsLeftToCSharp);
    }

    [Theory]
    [InlineData("list", "read list")]
    [InlineData("default", "byte")]
    [InlineData("array variable", "array bag")]
    public void AnArgumentOnlyCSharpCanTellTheSoleConstraintTakes_IsRefusedAtTheExpression(string argument, string signature)
    {
        var f = new BindingFragments();
        Declare(f, signature);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targets(argument)));

        Assert.Equal("MIST0699", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("array", "animal array|pet array")]
    [InlineData("array,cat", "animal array,pet|animal array,fur")]
    [InlineData("array,cat", "animal array,root|root array,cat")]
    [InlineData("array lambda", "animal array function|pet array function")]
    [InlineData("tuple", "tuple|signed tuple")]
    [InlineData("pair array", "long pair array|ulong pair array")]
    [InlineData("array,switch", "cat items,byte|animal array,byte")]
    public void AnArrayNoSignatureTakesBetterThanAnother_IsRefusedAtTheExpression(string arguments, string signatures)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targets(arguments)));

        Assert.Equal("MIST0699", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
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

        Assert.True(creation.IsLeftToCSharp);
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

    private static void Declare(BindingFragments f, string signatures)
    {
        var interner = f.Built.Interner;
        var int32 = f.Built.Type("Int32");
        var root = HandBuiltModel.Class("Root");
        var animal = HandBuiltModel.Class("Animal", root);
        var pet = new AbstractType("Pet", "Probe", new Scope(null), null, null);
        var cat = HandBuiltModel.Class("Cat", animal);
        var fur = new AbstractType("Fur", "Probe", new Scope(null), null, null);
        cat.BaseAbstractTypes.AddRange([pet, fur]);
        f.Types.DeclareTopLevelType("Cat", cat);
        _ = f.Local("cat", cat);
        _ = f.Local("text", f.Built.Type("String"));
        f.Built.Type("Int32").OperatorsList.Add(new Operator(OperatorKind.Plus, int32, [new Parameter("left", int32), new Parameter("right", int32)],
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsIntrinsic = true }));

        var sequence = new AbstractType("Sequence", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var readList = new AbstractType("ReadList", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        readList.BaseAbstractTypes.Add(sequence);
        var list = new ClassType("List", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        list.BaseAbstractTypes.Add(sequence);
        _ = f.Local("list", list);

        var topmost = new ClassType("Object", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var day = new EnumType("Day", "Clr", f.Types, null, null) { Assembly = MistAssembly.Ambient };
        day.MembersList.Add(new EnumMember("Monday", isDefault: false, value: null));
        f.Types.DeclareTopLevelType("Day", day);

        var array = new ClassType(WellKnownTypes.Array.Name, WellKnownTypes.Array.Namespace, new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard),
        };
        array.TypeParametersList.Add(new TypeParameter("TValue", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true });
        var items = new AbstractType("Items", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        items.TypeParametersList.Add(new TypeParameter("TItem", 0, items.Scope, items));
        array.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(items, [array.TypeParametersList[0]]));
        _ = f.Built.Model.RegisterType(array);
        _ = f.Local("array variable", f.Builder.Resolver.ConstructArray(cat, null));

        var emitted = EmittedTypes(f, cat, topmost);

        Parameter(f, "none").ConstraintsList.AddRange(signatures.Split('|').Select(signature => new ConstructorConstraint([.. signature.Split(',').Select(type => emitted.TryGetValue(type, out var named) ? named : type switch
        {
            "animal array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(animal, null)),
            "pet array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(pet, null)),
            "long function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("Int64")),
            "void function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("Void")),
            "text function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("String")),
            "cat array" => f.Builder.Resolver.ConstructArray(cat, null),
            "cat array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(cat, null)),
            "optional cat" => optional(cat),
            "optional string" => optional(f.Built.Type("String")),
            "optional object" => optional(topmost),
            "string or long function" => interner.GetOrCreateUnionType([f.Built.Type("String"), interner.GetOrCreateFunctionType([int32], f.Built.Type("Int64"))]),
            "cat or string function array" => f.Builder.Resolver.ConstructArray(
                interner.GetOrCreateFunctionType([int32], interner.GetOrCreateUnionType([cat, f.Built.Type("String")])), null),
            "regex" => new ClassType(WellKnownTypes.Regex.Name, WellKnownTypes.Regex.Namespace, new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            "cat or string array" => f.Builder.Resolver.ConstructArray(interner.GetOrCreateUnionType([cat, f.Built.Type("String")]), null),
            "root array" => f.Builder.Resolver.ConstructArray(root, null),
            "animal array" => f.Builder.Resolver.ConstructArray(animal, null),
            "pet array" => f.Builder.Resolver.ConstructArray(pet, null),
            "byte array" => f.Builder.Resolver.ConstructArray(f.Built.Type("Byte"), null),
            "int pair array" => pairs(int32),
            "long pair array" => pairs(f.Built.Type("Int64")),
            "ulong pair array" => pairs(f.Built.Type("UInt64")),
            "double pair array" => pairs(f.Built.Type("Double")),
            "long pair array function" => interner.GetOrCreateFunctionType([int32], pairs(f.Built.Type("Int64"))),
            "long pair array tuple" => interner.GetOrCreateTupleType([pairs(f.Built.Type("Int64")), f.Built.Type("Byte")]),
            "double pair array tuple" => interner.GetOrCreateTupleType([pairs(f.Built.Type("Double")), f.Built.Type("Byte")]),
            "tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(animal, null), f.Built.Type("Byte")]),
            "root tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(root, null), f.Built.Type("Byte")]),
            "signed tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(animal, null), f.Built.Type("SByte")]),
            "optional ulong function" => interner.GetOrCreateFunctionType([int32], optional(f.Built.Type("UInt64"))),
            "optional long function" => interner.GetOrCreateFunctionType([int32], optional(f.Built.Type("Int64"))),
            "optional byte" => optional(f.Built.Type("Byte")),
            "optional sbyte" => optional(f.Built.Type("SByte")),
            "optional long" => optional(f.Built.Type("Int64")),
            "cat items" => interner.GetOrCreateConstructedType(items, [cat]),
            "optional array bag" => optional(bag(f.Builder.Resolver.ConstructArray(animal, null))),
            "array bag" => bag(f.Builder.Resolver.ConstructArray(animal, null)),
            "byte bag" => bag(f.Built.Type("Byte")),
            "byte pair" => interner.GetOrCreateTupleType([f.Built.Type("Byte"), int32]),
            "long pair" => interner.GetOrCreateTupleType([f.Built.Type("Int64"), int32]),
            "read list" => readList,
            "sequence" => sequence,
            "object" => topmost,
            "root" => root,
            "animal" => animal,
            "cat" => cat,
            "pet" => pet,
            "fur" => fur,
            "int" => int32,
            "long" => f.Built.Type("Int64"),
            "byte" => f.Built.Type("Byte"),
            "sbyte" => f.Built.Type("SByte"),
            "ulong" => f.Built.Type("UInt64"),
            "double" => f.Built.Type("Double"),
            _ => f.Built.Type("String"),
        })])));

        IMistType pairs(IMistType first)
        {
            return f.Builder.Resolver.ConstructArray(interner.GetOrCreateTupleType([first, int32]), null);
        }

        IMistType optional(IMistType type)
        {
            return interner.GetOrCreateUnionType([type, f.Built.Type("Void")]);
        }

        static ClassType bag(IMistType source)
        {
            var type = HandBuiltModel.Class("Bag");
            type.CastOperatorsList.Add(new CastOperator(type, new Parameter("value", source), isImplicit: true,
                new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }));
            return type;
        }
    }

    private static Dictionary<string, IMistType> EmittedTypes(BindingFragments f, ClassType cat, ClassType topmost)
    {
        var interner = f.Built.Interner;
        var int32 = f.Built.Type("Int32");
        var absent = new StructType(WellKnownTypes.Void.Name, WellKnownTypes.Void.Namespace, new Scope(null), null, null);
        var optionalCat = interner.GetOrCreateUnionType([cat, absent]);
        var color = new EnumType("Color", "Probe", f.Types, null, null) { UnderlyingType = int32 };
        color.MembersList.Add(new EnumMember("Red", isDefault: false, value: null));
        f.Types.DeclareTopLevelType("Color", color);

        var box = generic(HandBuiltModel.Class("Box"));
        var crate = generic(HandBuiltModel.Class("Crate"));
        crate.BaseType = (MistType)closed(box, crate.TypeParametersList[0]);
        var task = generic(new ClassType(WellKnownTypes.TaskGeneric.Name, WellKnownTypes.TaskGeneric.Namespace, new Scope(null), null, null) { Assembly = MistAssembly.Ambient });
        var optionalBox = closed(box, optionalCat);
        var optionalUnknown = interner.GetOrCreateUnionType([UnknownType.Instance, absent]);
        box.PropertiesList.Add(new Property("Held", optionalUnknown, DeclarationFragments.Public) { DeclaringType = box, Getter = new PropertyAccessor { IsAuto = true } });

        var tag = HandBuiltModel.Class("Tag");
        tag.CastOperatorsList.Add(new CastOperator(f.Built.Type("Int64"), new Parameter("value", tag), isImplicit: true,
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }));
        var tagged = parameter(new TypeConstraint(tag));
        var circular = parameter(new KeywordConstraint(TypeParameterConstraintKind.Class));
        circular.ConstraintsList.Add(new TypeConstraint(circular));

        var buffer = generic(HandBuiltModel.Class("Buffer"));
        buffer.TypeParametersList[0].IsDependent = true;
        var intPair = interner.GetOrCreateTupleType([int32, int32]);
        var writtenPair = written("ValueTuple", int32, int32);
        var nullableInt = written("Nullable", int32);

        var types = new Dictionary<string, IMistType>(StringComparer.Ordinal)
        {
            ["cat function"] = interner.GetOrCreateFunctionType([int32], cat),
            ["optional cat function"] = interner.GetOrCreateFunctionType([int32], optionalCat),
            ["cat taker"] = interner.GetOrCreateFunctionType([cat], int32),
            ["optional cat taker"] = interner.GetOrCreateFunctionType([optionalCat], int32),
            ["color function"] = interner.GetOrCreateFunctionType([int32], color),
            ["object function"] = interner.GetOrCreateFunctionType([int32], topmost),
            ["color"] = color,
            ["box"] = closed(box, cat),
            ["optional box"] = optionalBox,
            ["unknown box"] = closed(box, UnknownType.Instance),
            ["int box"] = closed(box, int32),
            ["optional int box"] = closed(box, interner.GetOrCreateUnionType([int32, f.Built.Type("Void")])),
            ["crate"] = closed(crate, cat),
            ["box array"] = f.Builder.Resolver.ConstructArray(closed(box, cat), null),
            ["optional box array"] = f.Builder.Resolver.ConstructArray(optionalBox, null),
            ["box pair"] = interner.GetOrCreateTupleType([closed(box, cat), int32]),
            ["optional box pair"] = interner.GetOrCreateTupleType([optionalBox, int32]),
            ["task"] = closed(task, cat),
            ["void task"] = closed(task, f.Built.Type("Void")),
            ["pointer"] = new StructType("IntPtr", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            ["value type"] = new ClassType("ValueType", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            ["box parameter"] = parameter(new TypeConstraint(closed(box, cat))),
            ["class parameter"] = parameter(new KeywordConstraint(TypeParameterConstraintKind.Class)),
            ["struct parameter"] = parameter(new KeywordConstraint(TypeParameterConstraintKind.Struct)),
            ["tag parameter"] = tagged,
            ["chained tag parameter"] = parameter(new TypeConstraint(tagged)),
            ["circular parameter"] = circular,
            ["int pair"] = intPair,
            ["written pair"] = writtenPair,
            ["int pair box"] = closed(box, intPair),
            ["written pair box"] = closed(box, writtenPair),
            ["int pair function"] = interner.GetOrCreateFunctionType([int32], intPair),
            ["written pair function"] = interner.GetOrCreateFunctionType([int32], writtenPair),
            ["octet"] = interner.GetOrCreateTupleType([.. Enumerable.Repeat(int32, 8)]),
            ["written octet"] = written("ValueTuple", [.. Enumerable.Repeat(int32, 7), written("ValueTuple", int32)]),
            ["nullable int"] = nullableInt,
            ["nullable long"] = written("Nullable", f.Built.Type("Int64")),
            ["written byte pair"] = written("ValueTuple", f.Built.Type("Byte"), int32),
            ["nullable byte"] = written("Nullable", f.Built.Type("Byte")),
            ["nullable byte pair"] = written("Nullable", interner.GetOrCreateTupleType([f.Built.Type("Byte"), int32])),
            ["nullable int box"] = closed(box, nullableInt),
            ["optional unknown box"] = interner.GetOrCreateUnionType([closed(box, UnknownType.Instance), absent]),
            ["optional unknown"] = optionalUnknown,
            ["echo"] = interner.GetOrCreateFunctionType([optionalUnknown], optionalUnknown),
            ["buffer of three"] = closed(buffer, new LiftedType(int32, 3L)),
            ["buffer of four"] = closed(buffer, new LiftedType(int32, 4L)),
        };
        types["optional struct parameter"] = interner.GetOrCreateUnionType([types["struct parameter"], f.Built.Type("Void")]);

        foreach(var (name, type) in types)
        {
            _ = f.Local(name, type);
        }

        return types;

        IMistType written(string name, params IMistType[] arguments)
        {
            var definition = new StructType($"{name}<{new string(',', arguments.Length - 1)}>", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
            definition.TypeParametersList.AddRange(arguments.Select((_, i) => new TypeParameter($"T{i}", i, definition.Scope, definition)));
            return interner.GetOrCreateConstructedType(definition, arguments);
        }

        IMistType closed(ClassType definition, IMistType argument)
        {
            return interner.GetOrCreateConstructedType(definition, [argument]);
        }

        static ClassType generic(ClassType definition)
        {
            definition.TypeParametersList.Add(new TypeParameter("TItem", 0, definition.Scope, definition));
            return definition;
        }

        TypeParameter parameter(TypeParameterConstraint constraint)
        {
            var declared = new TypeParameter("TOther", 1, f.Types, null);
            declared.ConstraintsList.Add(constraint);
            return declared;
        }
    }

    private static readonly string[] Written =
    [
        "lambda", "number lambda", "optional cat lambda", "array lambda", "array", "lambda array", "text literal", "pair array", "pair array lambda",
        "pair array tuple", "sum", "number", "long number", "negative", "default", "number tuple", "sum tuple", "default tuple", "tuple", "void",
        "enum cast", "own enum cast", "switch", "unknown member", "unknown optional member", "call given unknown box", "call given unknown member",
        "call given cat", "coalesced unknown member",
    ];

    private static ExpressionNode[] Targets(string forms)
    {
        return [.. forms.Split(',').Select(form => Written.Contains(form) ? Targeted(form, "cat") : Value(form))];
    }

    private static ExpressionNode Targeted(string form, string element)
    {
        var array = list(Value(element));

        return form switch
        {
            "lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Value("x"), "Int32") },
            "number lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Number("5"), "Int32") },
            "optional cat lambda" => new LambdaFormExpressionNode { Lambda = OptionalCatLambda() },
            "array lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(array, "Int32") },
            "array" => array,
            "lambda array" => list(new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Value(element), "Int32") }),
            "text literal" => BindingFragments.Expression(new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"a\"") }),
            "pair array" => list(pair(Number("5"), Number("1"))),
            "pair array lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(list(pair(Number("5"), Number("1"))), "Int32") },
            "pair array tuple" => pair(list(pair(Number("5"), Number("1"))), Number("3")),
            "sum" => Sum("1", "2"),
            "number" => Number("5"),
            "long number" => Number("5L"),
            "negative" => BindingFragments.Expression(new NegateUnaryNode { Operand = MistAstGenerator.ExtractUnary(Number("5")) }),
            "default" => BindingFragments.Expression(new DefaultExpressionPrimaryNode { Type = BindingFragments.TypeName("Int32") }),
            "number tuple" => pair(Number("5"), Number("1")),
            "sum tuple" => pair(Sum("1", "2"), Number("4")),
            "default tuple" => pair(Targeted("default", element), Number("4")),
            "tuple" => pair(array, Number("3")),
            "void" => BindingFragments.Expression(new TypeLiteralExpressionPrimaryNode
            {
                TypeRef = new TypeReferenceNode { First = new VoidSingleTypeRefSingleTypeRefNode() },
            }),
            "enum cast" => enumCast("Day", "Monday"),
            "own enum cast" => enumCast("Color", "Red"),
            "unknown member" => BindingFragments.Expression(
                BindingFragments.Identifier("unknown box"), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Held") }),
            "unknown optional member" => BindingFragments.Expression(
                BindingFragments.Identifier("optional unknown box"), new OptionalMemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Held") }),
            "call given unknown box" => echo(Value("unknown box")),
            "call given unknown member" => echo(Targeted("unknown member", element)),
            "call given cat" => echo(Value("cat")),
            "coalesced unknown member" => coalesced(Targeted("unknown member", element), Number("5")),
            _ => Selection("1", "2"),
        };

        static ExpressionNode echo(ExpressionNode argument)
        {
            return BindingFragments.Expression(
                BindingFragments.Identifier("echo"), new InvocationSuffixPostfixSuffixNode { Arguments = BindingFragments.Arguments(argument) });
        }

        static ExpressionNode coalesced(ExpressionNode left, ExpressionNode right)
        {
            left.AsAssignment().Target.LogicalOrs = [right.AsAssignment().Target.Left];
            return left;
        }

        static ExpressionNode enumCast(string type, string member)
        {
            return BindingFragments.Expression(new CastExpressionUnaryNode
            {
                TargetType = BindingFragments.TypeName("Int32"),
                Operand = MistAstGenerator.ExtractUnary(BindingFragments.Expression(
                    BindingFragments.Identifier(type), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token(member) })),
            });
        }

        static ExpressionNode list(ExpressionNode first)
        {
            return BindingFragments.Expression(new ArrayLiteralExpressionPrimaryNode { Elements = new ArrayElementListNode { First = first } });
        }

        static ExpressionNode pair(ExpressionNode first, ExpressionNode second)
        {
            return BindingFragments.Expression(new TupleLiteralExpressionPrimaryNode
            {
                First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = first },
                Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = second },
            });
        }
    }

    private static ExpressionLambdaLambdaExpressionNode OptionalCatLambda()
    {
        var lambda = BindingFragments.Lambda(Number("5"), "Cat");
        var parameter = (TypedLambdaParamLambdaParamNode)((ParenthesizedLambdaParamsLambdaParameterListNode)lambda.Params).Params!.LambdaParam;
        parameter.Type = new TypeReferenceNode
        {
            First = BindingFragments.TypeName("Cat").First,
            SingleTypeRefs = [new VoidSingleTypeRefSingleTypeRefNode()],
        };
        return lambda;
    }

    private static ExpressionNode Selection(params string[] results)
    {
        var selection = BindingFragments.At<SwitchExpressionSuffixPostfixSuffixNode>(44);
        var arms = results.Select(result => new SwitchArmNode
        {
            Pattern = new PatternNode
            {
                OrPattern = new OrPatternNode
                {
                    Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = new DiscardPatternPrimaryPatternNode() } },
                },
            },
            Result = Number(result),
        }).ToList();
        selection.Arms = new SwitchArmListNode { SwitchArm = arms[0], SwitchArms = [.. arms.Skip(1)] };
        return BindingFragments.Expression(BindingFragments.Identifier("text"), selection);
    }

    private static ExpressionNode Sum(string left, string right)
    {
        var sum = Number(left);
        additiveOf(sum).Group0 = [new AdditiveNodeGroup0 { Operator = BindingFragments.Token("+"), Right = additiveOf(Number(right)).Left }];
        return sum;

        static AdditiveNode additiveOf(ExpressionNode expression)
        {
            return ((RelationalComparisonRelationalNode)expression.AsAssignment().Target.Left.Left.Left.Left).Left.Left.Left.Left.Left;
        }
    }

    private static ExpressionNode Number(string digits)
    {
        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token(digits);
        return BindingFragments.Expression(literal);
    }

    private static TypeParameter Parameter(BindingFragments f, string constraints)
    {
        var parameter = new TypeParameter("T", 0, f.Types, null);

        foreach(var written in constraints.Split(' '))
        {
            if(written.StartsWith("new(", StringComparison.Ordinal))
            {
                parameter.ConstraintsList.Add(new ConstructorConstraint(TypesOf(f, written[4..^1])));
            }
            else if(written != "none")
            {
                parameter.ConstraintsList.Add(new KeywordConstraint(Enum.Parse<TypeParameterConstraintKind>(written, ignoreCase: true)));
            }
        }

        f.Types.DeclareTopLevelType("T", parameter);
        return parameter;
    }

    private static List<IMistType> TypesOf(BindingFragments f, string names)
    {
        return names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => (IMistType)f.Built.Type(name)).ToList();
    }

    private static Expression Construct(BindingFragments f, string argumentTypes)
    {
        var types = TypesOf(f, argumentTypes);

        for(var i = 0; i < types.Count; i++)
        {
            _ = f.Local($"value{i}", types[i]);
        }

        return Construct(f, [.. types.Select((_, i) => Value($"value{i}"))]);
    }

    private static Expression Construct(BindingFragments f, params ExpressionNode[] arguments)
    {
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("T");
        creation.Arguments = BindingFragments.Arguments(arguments);
        return f.Bind(creation);
    }

    private static ExpressionNode Value(string name)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name));
    }
}