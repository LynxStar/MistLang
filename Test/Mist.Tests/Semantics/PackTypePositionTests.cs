using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// Tier 3: what a pack resolves to in the type positions that are not a bare spread (variadics
// Requirements 6.4 to 6.6, 7.7, 7.8 and 9.4). `(TArgs...)` is the one-slot tuple of the pack wherever a
// type is written, so a parameter declared with it takes one tuple and never a flat argument list;
// `TArgs[i]` is one element, and only of a pack whose declared size holds the index.
[Trait("Tier", "3")]
public sealed class PackTypePositionTests : ProgramModelProbe
{
    public PackTypePositionTests()
        : base("MistPackTypePosition_")
    {
    }

    protected override string Fixtures { get; } = """
        public class Plain<params TArgs>
        {
            public (TArgs...) Whole((TArgs...) kept)
            {
                (TArgs...) copy = kept;
                return copy;
            }

            public int Take((TArgs...) whole) { return TArgs.Length; }
            public int Both(params TArgs flat, (TArgs...) whole) { return TArgs.Length; }
            public int Relay(params TArgs args) { return this.Take(args...); }
        }

        public class Indexed<Type[2]:TArgs>
        {
            public TArgs[0] First;
            public TArgs[1] Second;

            public Indexed(TArgs[0] first, TArgs[1] second) { First = first; Second = second; }

            public TArgs[1] Copy()
            {
                TArgs[1] copy = Second;
                return copy;
            }
        }
        """;

    protected override string Preamble { get; } = """
        var plain = new Plain<int, string>();
        var indexed = new Indexed<int, string>(7, "x");
        """;

    [Fact]
    public void AParenthesizedSpread_IsTheTupleOfThePackInEveryTypePosition()
    {
        var plain = Declared();
        var whole = plain.MethodsList.Single(method => method.Name == "Whole");
        var pack = plain.TypeParametersList[0];
        var copy = Assert.Single(whole.Body!.Statements.OfType<LocalDeclarationStatement>()).Local;

        AssertTupleOf(pack, whole.ParametersList[0].Type);
        AssertTupleOf(pack, whole.ReturnType);
        AssertTupleOf(pack, copy.Type);
        Assert.False(whole.ParametersList[0].IsFlattened);
    }

    [Fact]
    public void AnIndexIntoAFixedSizePack_IsOneElementTypeInEveryTypePosition()
    {
        var model = BuildModel("", "", "", out var diagnostics);
        var indexed = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Indexed<>"]);
        var copy = indexed.MethodsList.Single(method => method.Name == "Copy");
        var second = Assert.IsType<PackElementType>(indexed.FieldsList[1].Type);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Same(indexed.TypeParametersList[0], second.Pack);
        Assert.Equal(1, second.Index);
        Assert.Same(second, indexed.ConstructorsList[0].ParametersList[1].Type);
        Assert.Same(second, copy.ReturnType);
        Assert.Same(second, Assert.Single(copy.Body!.Statements.OfType<LocalDeclarationStatement>()).Local.Type);
        Assert.NotSame(second, indexed.FieldsList[0].Type);
    }

    private static void AssertTupleOf(TypeParameter pack, IMistType type)
    {
        var element = Assert.Single(Assert.IsType<TupleType>(type).ElementTypes);

        Assert.Same(pack, Assert.IsType<SpreadType>(element).Operand);
    }

    private ClassType Declared()
    {
        var model = BuildModel("", "", "", out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        return Assert.IsType<ClassType>(model.TypesByFQN["Probe.Plain<>"]);
    }
}

[Trait("Tier", "2")]
public sealed class PackTypePositionFragmentTests
{
    [Theory]
    [InlineData("plain.Take((2, \"x\"))", 1)]
    [InlineData("plain.Both(1, \"x\", (2, \"y\"))", 3)]
    public void ATupleParameterOverAPack_TakesOneTupleOfThePacksElements(string expression, int arguments)
    {
        var f = ClosedPlain();
        var call = Assert.IsType<InvocationExpression>(f.BindPostfix(expression));
        var slot = Assert.IsType<TupleType>(call.ParameterTypes![^1], exactMatch: false);

        Assert.Equal(arguments, call.Arguments.Count);
        Assert.Equal(["Int32", "String"], slot.ElementTypes.Select(element => element.Name));
    }

    [Theory]
    [InlineData("plain.Take(2, \"x\")")]
    [InlineData("plain.Both(1, \"x\", 2, \"y\")")]
    public void ATupleParameterOverAPack_TakesNoFlatArgumentList(string expression)
    {
        var f = ClosedPlain();
        _ = f.BindPostfix(expression);

        _ = Assert.Single(f.Errors("MIST0385"));
    }

    [Fact]
    public void ASpreadForwardedIntoATupleParameterOverTheSamePack_IsTheTupleItself()
    {
        var f = new PackFragments();
        var (plain, pack) = Plain(f);
        var body = new Block(ParsedSyntax.Block("{ return this.Take(args...); }"));
        var relay = new Method("Relay", f.Int, [new Parameter("args", f.OpenTuple(pack)) { IsFlattened = true }], DeclarationFragments.Public)
        {
            Body = body,
            DeclaringType = plain,
            Scope = new MethodScope(plain.Scope),
        };
        BodyBinder.BindDelegate(relay, f.Binding.Builder);

        var returned = Assert.Single(body.Statements.OfType<ReturnStatement>()).Value;
        var argument = Assert.Single(Assert.IsType<InvocationExpression>(returned).Arguments);

        Assert.Empty(f.Binding.Errors());
        Assert.IsNotType<SpreadExpression>(argument);
        var element = Assert.Single(Assert.IsType<TupleType>(argument.Type).ElementTypes);
        Assert.Same(pack, Assert.IsType<SpreadType>(element).Operand);
    }

    [Theory]
    [InlineData("indexed.First", "Int32")]
    [InlineData("indexed.Second", "String")]
    [InlineData("indexed.Copy()", "String")]
    public void AnIndexedElement_IsTheTypeTheClosingPutAtThatIndex(string expression, string type)
    {
        var f = new PackFragments();
        var indexed = f.Class("Indexed<>");
        var pack = f.Pack("TArgs", indexed.Scope, owner: indexed);
        pack.PackLength = 2;
        indexed.TypeParametersList.Add(pack);
        indexed.FieldsList.Add(new Field("First", pack.ElementAt(0), default, DeclarationFragments.Public) { DeclaringType = indexed });
        indexed.FieldsList.Add(new Field("Second", pack.ElementAt(1), default, DeclarationFragments.Public) { DeclaringType = indexed });
        _ = CallFragments.Method(indexed, "Copy", pack.ElementAt(1), false);
        _ = f.Binding.Local("indexed", new ConstructedType(indexed, [f.PackValue(pack, f.Int, f.Text)]));

        var local = Assert.IsType<LocalDeclarationStatement>(f.Binding.BindStatement($"var element = {expression};"));

        Assert.Equal(type, local.Local.Type.Name);
    }

    [Theory]
    [InlineData("Bad<>", "public class Bad<params TArgs> { public void Use(TArgs[0] first) { } }", "MIST0409")]
    [InlineData("Bad<>", "public class Bad<Type[]:TArgs> { public TArgs[3] Field; }", "MIST0409")]
    [InlineData("Bad", "public class Bad { public static int Use<params T>(T[0] first) { return 0; } }", "MIST0409")]
    [InlineData("Bad<>", "public class Bad<Type[2]:TArgs> { public void Use(TArgs[2] third) { } }", "MIST0410")]
    [InlineData("Bad<>", "public class Bad<Type[2]:TArgs> { public TArgs[5] Field; }", "MIST0410")]
    [InlineData("Bad<>", "public class Bad<Type[0]:TArgs> { public void Use(TArgs[0] first) { } }", "MIST0410")]
    public void AnIndexThePacksDeclaredSizeDoesNotHold_IsRefused(string name, string declaration, string id)
    {
        var f = new PackFragments();
        _ = f.Binding.BuildClass(name, declaration);

        _ = Assert.Single(f.Binding.Errors());
        _ = Assert.Single(f.Binding.Errors(id));
    }

    [Theory]
    [InlineData("Good<>", "public class Good<Type[2]:TArgs> where TArgs : INamed { public string First(TArgs[0] a) { return a.Name(); } }")]
    [InlineData("Good", "public class Good { public static string First<Type[2]:T>(T[0] a) where T : INamed { return a.Name(); } }")]
    public void AnIndexedElement_AnswersForItsPacksConstraint(string name, string declaration)
    {
        var f = new PackFragments();
        var named = new AbstractType("INamed", "Probe", f.Binding.Types, null, null);
        _ = CallFragments.Method(named, "Name", f.Text, false);
        f.Binding.Register(named);
        var type = f.Binding.BuildClass(name, declaration);
        BodyBinder.BindDelegate(Assert.Single(type.MethodsList), f.Binding.Builder);

        Assert.Empty(f.Binding.Errors());
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 2)]
    [InlineData(4, 0)]
    public void AnIndexInsideTheDeclaredSize_IsAdmitted(int size, int index)
    {
        var f = new PackFragments();
        _ = f.Binding.BuildClass("Good<>", $"public class Good<Type[{size}]:TArgs> {{ public void Use(TArgs[{index}] element) {{ }} }}");

        Assert.Empty(f.Binding.Errors());
    }

    private static (ClassType Plain, TypeParameter Pack) Plain(PackFragments f)
    {
        var plain = f.Class("Plain<>");
        var pack = f.Pack("TArgs", plain.Scope, owner: plain);
        plain.TypeParametersList.Add(pack);
        var tuple = f.OpenTuple(pack);
        _ = CallFragments.Method(plain, "Take", f.Int, false, tuple);
        var both = CallFragments.Method(plain, "Both", f.Int, false, tuple, tuple);
        both.ParametersList[0].IsFlattened = true;
        return (plain, pack);
    }

    private static BindingFragments ClosedPlain()
    {
        var f = new PackFragments();
        var (plain, pack) = Plain(f);
        _ = f.Binding.Local("plain", new ConstructedType(plain, [f.PackValue(pack, f.Int, f.Text)]));
        return f.Binding;
    }
}