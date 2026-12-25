using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class EnumObjectEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType root = new("Object", "System", new Scope(null), null, null);
    private readonly EnumType mode;

    public EnumObjectEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
        mode = new EnumType("Mode", "Probe", null, null, null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self), UnderlyingType = built.Type("Int32") };
        mode.MembersList.Add(new EnumMember("Idle", true, HandBuiltModel.Literal(built.Type("Int32"), 0L)));
    }

    [Theory]
    [InlineData(false, "MistEnums.Same(a, b)")]
    [InlineData(true, "!MistEnums.Same(a, b)")]
    public void TwoObjectsAreComparedByTheVariantTheyHold(bool negated, string expected)
    {
        Assert.Equal(expected, Render(Compare(negated ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal, root, root)));
    }

    [Fact]
    public void AnObjectIsTestedForItsTypeAheadOfTheVariant()
    {
        var variant = new MemberAccessExpression(HandBuiltModel.Node(),
            new TypeReferenceExpression(HandBuiltModel.Node(), mode), "Idle", mode, member: new EnumMemberResult(mode.MembersList[0], mode));
        var tested = new IsPatternExpression(HandBuiltModel.Node(), Local("a", root),
            new ComparisonPattern(HandBuiltModel.Node(), root, ComparisonKind.Equal, variant), built.Type("Boolean"));

        Assert.Equal("((object)a is Probe.Mode __e1 && __e1 == Probe.Mode.Idle)", Render(tested));
    }

    [Theory]
    [InlineData("Mode", "MistEnums")]
    [InlineData("Mode?", "MistEnums")]
    [InlineData("T", "MistEnums")]
    [InlineData("Object", "MistEnums")]
    [InlineData("Int32", null)]
    [InlineData("Holder", null)]
    public void OnlyALocationThatMayHoldAnEnumIsExchangedByTheHelper(string location, string? helper)
    {
        IMistType type = location switch
        {
            "Mode" => mode,
            "Mode?" => new UnionType([mode, built.Type("Void")]),
            "T" => new TypeParameter("T", 0, new Scope(null), null),
            "Object" => root,
            "Int32" => built.Type("Int32"),
            _ => HandBuiltModel.Class("Holder"),
        };

        Assert.Equal(helper is null ? null : $"{helper}.CompareExchange", EnumObjects.Exchange(Exchange(type)));
    }

    [Theory]
    [InlineData("exchange", true)]
    [InlineData("objects", true)]
    [InlineData("enums", false)]
    public void AnEnumTellsItsNumberOnlyWhereABodyAsksForIt(string body, bool told)
    {
        Expression root = body switch
        {
            "exchange" => Exchange(mode),
            "objects" => Compare(BinaryOperatorKind.Equal, this.root, this.root),
            _ => Compare(BinaryOperatorKind.Equal, mode, mode),
        };
        using var entered = EnumObjects.Enter([root]);
        var writer = new CSharpWriter();
        EnumEmitter.Emit(mode, writer, new DiagnosticBag());

        Assert.Equal(told, EnumObjects.Used());
        Assert.Equal(told, writer.ToString().Contains("uint MistEnum.Number => ", StringComparison.Ordinal));
    }

    private static InvocationExpression Exchange(IMistType location)
    {
        var filled = new TypeParameter("T", 0, new Scope(null), null);
        var method = new Method("CompareExchange", filled, [new Parameter("location1", filled)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = new ClassType("Interlocked", "System.Threading", new Scope(null), null, null),
        };
        method.TypeParametersList.Add(filled);
        return new InvocationExpression(HandBuiltModel.Node(), Local("exchange", location), [Local("held", location)], location, method, [location]);
    }

    private BinaryExpression Compare(BinaryOperatorKind kind, IMistType left, IMistType right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), Local("a", left), kind, Local("b", right), built.Type("Boolean"));
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}