using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class OperatorDeclarationTests
{
    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = typeof(OperatorDeclarationTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(OperatorBuilder).Assembly;

        Assert.All([typeof(OperatorDeclarations), typeof(OperatorSignature), typeof(IOperatorSteps), typeof(ICastOperatorSteps)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [InlineData("+", OperatorKind.Plus)]
    [InlineData("-", OperatorKind.Minus)]
    [InlineData("*", OperatorKind.Star)]
    [InlineData("/", OperatorKind.Slash)]
    [InlineData("%", OperatorKind.Modulo)]
    [InlineData("==", OperatorKind.EqualEqual)]
    [InlineData("!=", OperatorKind.NotEqual)]
    [InlineData("<=", OperatorKind.LessThanOrEqual)]
    [InlineData(">=", OperatorKind.GreaterThanOrEqual)]
    [InlineData("<", OperatorKind.LessThan)]
    [InlineData(">", OperatorKind.GreaterThan)]
    [InlineData("&&", OperatorKind.LogicalAnd)]
    [InlineData("||", OperatorKind.LogicalOr)]
    [InlineData("!", OperatorKind.Exclamation)]
    public void EverySymbolNamesItsKind(string symbol, OperatorKind expected)
    {
        Assert.Equal(expected, OperatorDeclarations.KindOf(Operator($"static Int32 operator {symbol}() {{ }}").Symbol));
    }

    [Theory]
    [InlineData(OperatorKind.Exclamation, 0, "1")]
    [InlineData(OperatorKind.Exclamation, 1, null)]
    [InlineData(OperatorKind.Exclamation, 2, "1")]
    [InlineData(OperatorKind.Minus, 0, "1 2")]
    [InlineData(OperatorKind.Minus, 1, null)]
    [InlineData(OperatorKind.Minus, 2, null)]
    [InlineData(OperatorKind.Minus, 3, "1 2")]
    [InlineData(OperatorKind.Plus, 0, "2")]
    [InlineData(OperatorKind.Plus, 1, "2")]
    [InlineData(OperatorKind.Plus, 2, null)]
    [InlineData(OperatorKind.Plus, 3, "2")]
    [InlineData(OperatorKind.LogicalOr, 1, "2")]
    public void ACountThatDoesNotFitNamesTheCountsThatDo(OperatorKind kind, int count, string? expected)
    {
        var counts = OperatorDeclarations.ExpectedCounts(kind, count);

        Assert.Equal(expected, counts is null ? null : string.Join(" ", counts));
    }

    [Theory]
    [InlineData("static Result", true)]
    [InlineData("static Result<Int32>", true)]
    [InlineData("static Result | void", true)]
    [InlineData("static Standard.Result", true)]
    [InlineData("static A.B.Result", true)]
    [InlineData("static void | Result", false)]
    [InlineData("static Int32", false)]
    [InlineData("static result", false)]
    [InlineData("static MyResult", false)]
    [InlineData("static Standard.MyResult", false)]
    [InlineData("static Result.Value", false)]
    [InlineData("static (Result, Result)", false)]
    [InlineData("static intrinsic Result", false)]
    [InlineData("intrinsic static Standard.Result", false)]
    public void ACloneOmitsAnOperatorWrittenToReturnResultUnlessItIsIntrinsic(string head, bool expected)
    {
        var declaration = Operator($"{head} operator +(Int32 left, Int32 right) {{ }}");
        var onClone = new Steps(Modifiers("static"), 2);
        var onSource = new Steps(Modifiers("static"), 2);

        OperatorDeclarations.Construct(declaration, hostIsClone: true, onClone);
        OperatorDeclarations.Construct(declaration, hostIsClone: false, onSource);

        Assert.Equal(expected, OperatorDeclarations.IsOmittedFromClone(declaration));
        Assert.Equal(expected, onClone.Events.Count == 0);
        Assert.NotEmpty(onSource.Events);
    }

    [Theory]
    [InlineData("static", 2, "")]
    [InlineData("", 2, "NotStatic ")]
    [InlineData("static async", 2, "Async ")]
    [InlineData("static", 1, "count:2:1 ")]
    [InlineData("async", 3, "NotStatic Async count:2:3 ")]
    public void AnOperatorIsRegisteredAfterEveryRefusal(string modifiers, int count, string refusals)
    {
        var steps = new Steps(Modifiers(modifiers), count);

        OperatorDeclarations.Construct(Operator("static Int32 operator *() { }"), hostIsClone: false, steps);

        Assert.Equal(
            $"generics:Star return signature {refusals}create:Star constraints attributes register", string.Join(" ", steps.Events));
    }

    [Theory]
    [InlineData("static", 1, "", true)]
    [InlineData("", 1, "NotStatic ", true)]
    [InlineData("static async", 1, "Async ", true)]
    [InlineData("static", 2, "ExtraParameters ", true)]
    [InlineData("async", 3, "NotStatic Async ExtraParameters ", true)]
    [InlineData("static", 0, "SourceMissing", false)]
    [InlineData("async", 0, "NotStatic Async SourceMissing", false)]
    public void ACastIsRegisteredFromItsFirstParameterOrNotAtAll(string modifiers, int count, string refusals, bool isRegistered)
    {
        foreach(var form in new[] { "implicit", "explicit" })
        {
            var steps = new Steps(Modifiers(modifiers), count);

            OperatorDeclarations.ConstructCast(
                ParsedSyntax.Parse($"static {form} operator Int32() {{ }}", MistParser.WithPositions.ParseCastOperatorDeclaration), steps);

            var registration = isRegistered ? $"create:p0:{form} attributes register" : "";
            Assert.Equal($"signature target {refusals}{registration}", string.Join(" ", steps.Events));
            Assert.Same(isRegistered ? steps.Parameters[0] : null, steps.Source);
        }
    }

    [Fact]
    public void ASymbolWithoutAKindStopsBeforeAnythingIsResolved()
    {
        var declaration = Operator("static Int32 operator +(Int32 left, Int32 right) { }");
        declaration.Symbol = null!;
        var steps = new Steps(Modifiers("static"), 2);

        OperatorDeclarations.Construct(declaration, hostIsClone: false, steps);

        Assert.Equal(["unrecognized"], steps.Events);
    }

    private static OperatorDeclarationNode Operator(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseOperatorDeclaration);
    }

    private static MemberModifiers Modifiers(string written)
    {
        return new MemberModifiers
        {
            IsStatic = written.Contains("static", StringComparison.Ordinal),
            IsAsync = written.Contains("async", StringComparison.Ordinal),
        };
    }

    private sealed class Steps(MemberModifiers modifiers, int count) : IOperatorSteps, ICastOperatorSteps
    {
        public List<string> Events { get; } = [];

        public List<Parameter> Parameters { get; } =
            [.. Enumerable.Range(0, count).Select(i => new Parameter($"p{i}", HandBuiltModel.Class("Value")))];

        public IParameter? Source { get; private set; }

        public OperatorSignature ResolveSignature()
        {
            Events.Add("signature");
            return new OperatorSignature(modifiers, Parameters);
        }

        public void Refuse(OperatorRefusal refusal)
        {
            Events.Add(refusal.ToString());
        }

        public void BuildAttributes()
        {
            Events.Add("attributes");
        }

        public void Register()
        {
            Events.Add("register");
        }

        public void DeclareTypeParameters(OperatorKind kind)
        {
            Events.Add($"generics:{kind}");
        }

        public void ResolveReturn()
        {
            Events.Add("return");
        }

        public void RefuseCount(int[] expected, int actual)
        {
            Events.Add($"count:{string.Join("|", expected)}:{actual}");
        }

        public void Create(OperatorKind kind)
        {
            Events.Add($"create:{kind}");
        }

        public void ResolveConstraints()
        {
            Events.Add("constraints");
        }

        public void Unrecognized(OperatorSymbolNode symbol)
        {
            Events.Add("unrecognized");
        }

        public void ResolveTarget()
        {
            Events.Add("target");
        }

        public void Create(IParameter source, bool isImplicit)
        {
            Source = source;
            Events.Add($"create:{source.Name}:{(isImplicit ? "implicit" : "explicit")}");
        }
    }
}