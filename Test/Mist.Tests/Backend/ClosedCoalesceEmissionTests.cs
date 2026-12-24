using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// `T | string` closed at int holds no void, and closed at int? it holds one.
[Trait("Tier", "2")]
public sealed class ClosedCoalesceEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter open = new("T", 0, new Scope(null), null);
    private readonly EnumType integer;

    public ClosedCoalesceEmissionTests()
    {
        integer = HandBuiltModel.Enum("Kind", built.Type("Int32"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ACoalesceKeepsItsTestOnlyWhereTheClosingBringsVoid(bool optional, bool tests)
    {
        var written = Union(open, built.Type("String"));
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), Local("held", written), Local("other", built.Type("String")), written);
        using var closing = Closing(optional);
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(coalesce, writer, new DiagnosticBag());

        Assert.Equal(tests, writer.ToString().Contains("other", StringComparison.Ordinal));
        Assert.Contains("held", writer.ToString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ACoalescingAssignmentWritesOnlyWhereTheClosingBringsVoid(bool optional, bool writes)
    {
        var written = Union(open, built.Type("String"));
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), Local("held", written), Local("other", built.Type("String")), written, isCoalescing: true);
        using var closing = Closing(optional);
        var writer = new CSharpWriter();

        BodyEmitter.EmitStatement(new ExpressionStatement(assignment), writer, new DiagnosticBag());

        Assert.Equal(writes, writer.ToString().Contains("other", StringComparison.Ordinal));
        Assert.Equal(!writes, writer.ToString().Trim() == "_ = held;");
    }

    [Fact]
    public void AnOpenOperandAndOneNoClosingDecides_AreNotPresent()
    {
        Assert.False(BodyEmitter.IsClosedPresent(open));
        Assert.False(BodyEmitter.IsClosedPresent(built.Type("String")));
        Assert.False(BodyEmitter.IsClosedPresent(Union(built.Type("String"), built.Type("Void"))));
    }

    private IDisposable Closing(bool optional)
    {
        IMistType argument = optional ? Union(integer, built.Type("Void")) : integer;
        return TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [argument]));
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return built.Interner.GetOrCreateUnionType([.. constituents]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }
}