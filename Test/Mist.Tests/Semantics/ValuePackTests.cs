using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// The value side of a pack: a flat argument list collapsing into one parameter slot, and the spread
/// that puts one back. Arity is a floor rather than a count, which every assertion here turns on.
/// </summary>
[Trait("Tier", "2")]
public sealed class ValuePackTests
{
    [Theory]
    [InlineData("Calls.Describe(1, \"x\", true)")]
    [InlineData("Calls.Describe(1)")]
    [InlineData("Calls.Describe()")]
    public void FlatArgumentsCollapseIntoThePackSlot(string expression)
    {
        var f = new PackFragments();
        var calls = f.Class("Calls");
        var describe = CallFragments.Method(calls, "Describe", f.Int, true);
        var pack = f.Pack("TArgs", describe.Scope!);
        describe.TypeParametersList.Add(pack);
        describe.ParametersList.Add(new Parameter("args", f.OpenTuple(pack)) { IsFlattened = true });

        _ = Assert.IsType<InvocationExpression>(f.Binding.BindPostfix(expression));
        Assert.Empty(f.Binding.Errors());
    }

    [Fact]
    public void FixedParametersBindInwardFromBothEnds()
    {
        var f = Middle();
        _ = Assert.IsType<InvocationExpression>(f.BindPostfix("Calls.Middle(1, \"a\", \"b\", true)"));

        Assert.Empty(f.Errors());
    }

    [Fact]
    public void TooFewForTheFixedParameters_IsStillRefused()
    {
        var f = Middle();
        _ = f.BindPostfix("Calls.Middle(1)");

        _ = Assert.Single(f.Errors("MIST0385"));
    }

    [Fact]
    public void TupleSpread_ExpandsIntoArgumentSlots()
    {
        var f = Add2();
        var body = f.Binding.BindStatements("var pair = (10, 20); var sum = Calls.Add2(pair...);");
        var call = body.Statements
            .OfType<LocalDeclarationStatement>()
            .Select(d => d.Initializer)
            .OfType<InvocationExpression>()
            .Single();

        Assert.Equal(2, call.Arguments.Count);
    }

    /// <summary>
    /// The homogeneous form is C#'s, position rule included: its arguments are whatever runs off
    /// the end of the fixed ones, which no earlier slot can collect.
    /// </summary>
    [Fact]
    public void AParamsArrayThatIsNotLast_IsRefused()
    {
        var f = BindMember("public static int M(params int[] xs, string tail) { return 0; }");

        _ = Assert.Single(f.Errors("MIST0413"));
    }

    /// <summary>
    /// A value pack binds inward from both ends, so the middle is exactly where the Binding_Rule expects
    /// it, and MiddleCount, which the banked sample runs, is declared that way.
    /// </summary>
    [Theory]
    [InlineData("public static int M(params int[] xs) { return 0; }")]
    [InlineData("public static int M(string head, params int[] xs) { return 0; }")]
    [InlineData("public static int M<TFirst, params TMid, TLast>(TFirst f, params TMid m, TLast l) { return 0; }")]
    public void ADeclarationCSharpWouldAccept_AndAMiddlePack_AreNot(string declaration)
    {
        Assert.Empty(BindMember(declaration).Errors("MIST0413"));
    }

    /// <summary>
    /// Variadics Requirements 7.9 and 13.5, on declarations nothing instantiates or calls: a list has one
    /// `params`, whichever of a tuple or an array each of them would collect.
    /// </summary>
    [Theory]
    [InlineData("Bad<>", "public class Bad<params TArgs> { public void M(params TArgs a, params TArgs b) { } }")]
    [InlineData("Bad<>", "public class Bad<params TArgs> { public void M(params TArgs a, params string[] b) { } }")]
    [InlineData("Bad<>", "public class Bad<params TArgs> { public Bad(params TArgs a, params TArgs b) { } }")]
    [InlineData("IBad<>", "public abstract IBad<params TArgs> { int Take(params TArgs a, params TArgs b); }")]
    [InlineData("Bad", "public class Bad { public static int M<params TArgs>(params TArgs a, params TArgs b) { return 0; } }")]
    [InlineData("Bad", "public class Bad { public static int M(params int[] a, params int[] b) { return 0; } }")]
    [InlineData("Bad<>", "public class Bad<params TArgs> { public void M(params int[] a, params TArgs b) { } }")]
    public void ASecondParamsInOneList_IsRefusedAtTheDeclaration(string name, string declaration)
    {
        var f = new PackFragments();
        if(name == "IBad<>")
        {
            _ = f.BuildAbstract(name, declaration);
        }
        else
        {
            _ = f.Binding.BuildClass(name, declaration);
        }

        var error = Assert.Single(f.Binding.Errors("MIST0405"));

        Assert.Contains("'b' is a second 'params' parameter after 'a'", error.Message);
    }

    [Fact]
    public void EveryParamsAfterTheFirst_IsRefusedOnItsOwn()
    {
        var f = new PackFragments();
        _ = f.Binding.BuildClass("Bad<>", "public class Bad<params TArgs> { public void M(params TArgs a, params TArgs b, params TArgs c) { } }");

        Assert.Equal(["'b' is a second", "'c' is a second"], f.Binding.Errors("MIST0405").Select(error => error.Message[..15]));
    }

    [Fact]
    public void ASecondParamsInALocalFunctionsList_IsRefused()
    {
        var f = new PackFragments();
        _ = f.Binding.BindStatements("int Count(params int[] a, int mid, params int[] b) { return 0; }");

        _ = Assert.Single(f.Binding.Errors("MIST0405"));
    }

    [Fact]
    public void TheRefusedParams_IsLeftAPlainTupleParameter()
    {
        var f = new PackFragments();
        var type = f.Binding.BuildClass("Bad<>", "public class Bad<params TArgs> { public void M(params TArgs a, params TArgs b) { } }");
        var method = Assert.Single(type.MethodsList);

        Assert.Equal([true, false], method.ParametersList.Select(parameter => parameter.IsFlattened));
        Assert.True(method.ParametersList[1].Type is TupleType { ElementTypes: [SpreadType] });
    }

    [Theory]
    [InlineData("public static int M(params int[] a, params int[] b) { return 0; }", 1)]
    [InlineData("public static int M(params int[] a, string mid, params int[] b) { return 0; }", 1)]
    [InlineData("public static int M<params TArgs>(params TArgs a, params int[] b, string tail) { return 0; }", 0)]
    [InlineData("public static int M(params int x, string tail) { return 0; }", 0)]
    public void OnlyAWellFormedArrayStillAbsorbing_IsRefusedForItsPosition(string declaration, int notLast)
    {
        Assert.Equal(notLast, BindMember(declaration).Errors("MIST0413").Count());
    }

    [Theory]
    [InlineData("public static int M(params int x) { return 0; }", "its type 'int' cannot collect a flat argument list")]
    [InlineData("public static int M<T>(params T x) { return 0; }", "its type 'T' cannot collect a flat argument list")]
    [InlineData("public static int M(params string s) { return 0; }", "its type 'string' cannot collect a flat argument list")]
    [InlineData("public static int M(params ref int[] xs) { return 0; }", "it is passed by reference")]
    [InlineData("public static int M(params ref Standard.List<int> xs) { return 0; }", "it is passed by reference")]
    public void AParamsThatCannotCollectAFlatListOfValues_IsRefused(string declaration, string reason)
    {
        var error = Assert.Single(BindMember(declaration, collections: true).Errors("MIST0414"));

        Assert.Contains(reason, error.Message);
    }

    [Theory]
    [InlineData("public static int M(params int[] xs) { return 0; }")]
    [InlineData("public static int M(string head, params int[] xs) { return 0; }")]
    [InlineData("public static int M(params int[]? xs) { return 0; }")]
    [InlineData("public static int M(params Standard.List<int> xs) { return 0; }")]
    [InlineData("public static int M(params Standard.IEnumerable<int> xs) { return 0; }")]
    [InlineData("public static int M(params Standard.Span<int, 2> xs) { return 0; }")]
    [InlineData("public static int M(params (int, string) pair) { return 0; }")]
    [InlineData("public static int M<params TArgs>(int head, params TArgs args, string[] names) { return 0; }")]
    [InlineData("public static int M<TFirst, params TMid, TLast>(TFirst f, params TMid m, TLast l) { return 0; }")]
    public void AListWithOneWellFormedParams_IsNotRefused(string declaration)
    {
        Assert.Empty(BindMember(declaration, collections: true).Errors());
    }

    [Theory]
    [InlineData("var n = Calls.Listed(1, 2, 3);")]
    [InlineData("var n = Calls.Listed();")]
    [InlineData("var whole = new Standard.List<int>(); var n = Calls.Listed(whole);")]
    [InlineData("var n = Calls.Optional(1, 2);")]
    [InlineData("var n = Calls.Applied(x => x + 1, x => x * 2);")]
    public void FlatArgumentsCollapseIntoAParamsCollection(string statements)
    {
        var f = new PackFragments();
        var list = RegisterCollections(f);
        var calls = f.Class("Calls");
        var ints = new ConstructedType(list, [f.Int]);
        var array = f.Types.Resolver.ConstructArray(f.Int, length: null);
        var function = f.Binding.Built.Interner.GetOrCreateFunctionType([f.Int], f.Int);
        var funcs = new ConstructedType(list, [function]);
        var listed = CallFragments.Method(calls, "Listed", f.Int, true, ints);
        listed.ParametersList[0].IsFlattened = true;
        var optional = CallFragments.Method(calls, "Optional", f.Int, true, new UnionType([array, f.Binding.Built.Type("Void")]));
        optional.ParametersList[0].IsFlattened = true;
        var applied = CallFragments.Method(calls, "Applied", f.Int, true, funcs);
        applied.ParametersList[0].IsFlattened = true;

        var body = f.Binding.BindStatements(statements);

        _ = Assert.IsType<InvocationExpression>(body.Statements.OfType<LocalDeclarationStatement>().Last().Initializer);
        Assert.Empty(f.Binding.Errors());
    }

    [Theory]
    [InlineData("public static int M(params Standard.List<int> xs, string tail) { return 0; }", "MIST0413")]
    [InlineData("public static int M(params Standard.List<int> a, params Standard.List<int> b) { return 0; }", "MIST0405")]
    [InlineData("public static int M<params TArgs>(params TArgs a, params Standard.List<int> b) { return 0; }", "MIST0405")]
    public void AParamsCollection_CountsAsTheOneParamsOfItsList(string declaration, string id)
    {
        _ = Assert.Single(BindMember(declaration, collections: true).Errors(id));
    }

    /// <summary>
    /// The projections a spread member stands for, found per CONSTRUCTION: the same Bundle has
    /// three where its pack holds three, so they cannot be declared with the type.
    /// </summary>
    [Theory]
    [InlineData("b.Item1")]
    [InlineData("b.Item2")]
    [InlineData("b.Item3")]
    public void SpreadProjections_ExistPerConstruction(string access)
    {
        var f = ProjectionReceiver("b");
        _ = f.BindPostfix(access);

        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ProjectionPastTheEndOfThePack_IsRefused()
    {
        var f = ProjectionReceiver("b");
        _ = f.BindPostfix("b.Item4");

        _ = Assert.Single(f.Errors("MIST0301"));
    }

    /// <summary>
    /// A projection is inherited like the aggregate it reads, closed by each base clause on the way down
    /// -- a struct's flattened base included -- and still bounded by that base's pack.
    /// </summary>
    [Theory]
    [InlineData("sub", "sub.Item2", "string")]
    [InlineData("gen", "gen.Item1", "long")]
    [InlineData("open", "open.Item2", "char")]
    [InlineData("flat", "flat.Item2", "string")]
    [InlineData("flat", "flat.Slot1", "int")]
    public void AProjectionIsInheritedThroughEachBaseClause(string receiver, string access, string expected)
    {
        var f = ProjectionReceiver(receiver);

        var local = Assert.IsType<LocalDeclarationStatement>(f.BindStatement($"var x = {access};"));

        Assert.Equal(expected, TypeDisplay.Mist(local.Local.Type));
    }

    [Fact]
    public void AnInheritedProjectionPastTheEndOfTheBasesPack_IsRefused()
    {
        var f = ProjectionReceiver("sub");
        _ = f.BindPostfix("sub.Item3");

        _ = Assert.Single(f.Errors("MIST0301"));
    }

    [Fact]
    public void SpreadOfSomethingWithNoKnownLength_IsRefused()
    {
        var f = Add2();
        _ = f.Binding.Local("n", f.Int);
        _ = f.Binding.BindPostfix("Calls.Add2(n...)");

        _ = Assert.Single(f.Binding.Errors("MIST0415"));
    }

    [Fact]
    public void SpreadOfAnOpenPack_IsRefused()
    {
        var f = Add2();
        var pack = f.Pack("TArgs", f.Binding.Types);
        _ = f.Binding.Local("args", f.OpenTuple(pack));
        _ = f.Binding.BindPostfix("Calls.Add2(args...)");

        _ = Assert.Single(f.Binding.Errors("MIST0415"));
    }

    private static BindingFragments Middle()
    {
        var f = new PackFragments();
        var middle = CallFragments.Method(f.Class("Calls"), "Middle", f.Int, true);
        var first = BindingFragments.Parameter(middle, "TFirst");
        var pack = f.Pack("TMid", middle.Scope!, ordinal: 1);
        middle.TypeParametersList.Add(pack);
        var last = BindingFragments.Parameter(middle, "TLast");
        middle.ParametersList.AddRange(
            [new Parameter("f", first), new Parameter("m", f.OpenTuple(pack)) { IsFlattened = true }, new Parameter("l", last)]);
        return f.Binding;
    }

    private static PackFragments Add2()
    {
        var f = new PackFragments();
        _ = CallFragments.Method(f.Class("Calls"), "Add2", f.Int, true, f.Int, f.Int);
        return f;
    }

    private static BindingFragments BindMember(string declaration, bool collections = false)
    {
        var f = new PackFragments();
        if(collections)
        {
            _ = RegisterCollections(f);
        }

        _ = f.Binding.BuildClass("Subject", $"public class Subject {{ {declaration} }}");
        return f.Binding;
    }

    private static ClassType RegisterCollections(PackFragments f)
    {
        var enumerable = new AbstractType("IEnumerable<>", "Standard", f.Binding.Types, null, null);
        _ = CallFragments.Parameter(enumerable, "TElement");
        f.Binding.Register(enumerable);

        var list = f.Binding.Built.Type("List<>");
        var item = CallFragments.Parameter(list, "T");
        list.BaseAbstractTypes.Add(new ConstructedType(enumerable, [item]));
        _ = CallFragments.Method(list, "Add", f.Binding.Built.Type("Void"), false, item);
        f.Binding.Register(list);

        var span = new StructType("Span<,>", "Standard", f.Binding.Types, null, null);
        _ = CallFragments.Parameter(span, "T");
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = f.Int });
        f.Binding.Register(span);
        return list;
    }

    private static BindingFragments ProjectionReceiver(string name)
    {
        var f = new PackFragments();
        ConcreteType basis = name == "flat" ? HandBuiltModel.Struct("Pair<>") : HandBuiltModel.Class("Bundle<>");
        var pack = f.Pack("TArgs", basis.Scope, owner: basis);
        basis.TypeParametersList.Add(pack);
        var tuple = f.OpenTuple(pack);
        basis.FieldsList.Add(new Field("Item", tuple, default, DeclarationFragments.Public) { DeclaringType = basis });

        ConstructedType close(params IMistType[] elements)
        {
            return new ConstructedType(basis, [f.PackValue(pack, elements)]);
        }

        IMistType receiver = name switch
        {
            "b" => close(f.Int, f.Text, f.Bool),
            "sub" => HandBuiltModel.Class("Sub", close(f.Int, f.Text)),
            "flat" => flat(),
            _ => generic(),
        };
        _ = f.Binding.Local(name, receiver);
        return f.Binding;

        StructType flat()
        {
            _ = CallFragments.Property(basis, "Slot", tuple);
            return new StructType("Flat", "Probe", f.Binding.Types, null, null) { BaseType = close(f.Int, f.Text) };
        }

        ConstructedType generic()
        {
            if(name == "gen")
            {
                var gen = HandBuiltModel.Class("Gen<>");
                var type = CallFragments.Parameter(gen, "T");
                gen.BaseType = close(type, f.Text);
                return new ConstructedType(gen, [f.Binding.Built.Type("Int64")]);
            }

            var open = HandBuiltModel.Class("Open<>");
            var rest = f.Pack("Us", open.Scope, owner: open);
            open.TypeParametersList.Add(rest);
            open.BaseType = close(new SpreadType(rest));
            return new ConstructedType(open, [f.PackValue(rest, f.Bool, f.Binding.Built.Type("Char"))]);
        }
    }
}