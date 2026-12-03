using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CloneResultPurityTests
{
    private const string Writes = "MIST0137";

    private readonly HandBuiltModel model = new();
    private readonly ClassType point = HandBuiltModel.Class("Point");
    private readonly ClassType probe = HandBuiltModel.Class("Probe");
    private readonly ClassType integer;

    public CloneResultPurityTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
    }

    [Fact]
    public void ADerivedCloneThatIsNotOwnedGivesTheScopeItsOwnObject_SoAPureBodyMayChangeIt()
    {
        Assert.Empty(Bump(derived: true));
    }

    [Fact]
    public void AWrittenCloneOfAnOrdinaryTypeIsNotVerifiedFresh_SoChangingItsResultIsAWrite()
    {
        Assert.Contains(Bump(derived: false), finding => finding.Number.Value == Writes);
    }

    // pure int Bump(Point p) { var c = p.Clone(); c.X = c.X + 1; return c.X; }
    private IReadOnlyList<Diagnostic> Bump(bool derived)
    {
        var x = new Field("X", integer, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = point };
        point.FieldsList.Add(x);
        var made = new Constructor("Point", point, [], new MemberModifiers { Accessibility = Accessibility.Public, IsPure = true })
        {
            DeclaringType = point,
            Body = HandBuiltModel.Block(),
        };
        point.ConstructorsList.Add(made);
        var clone = new Method("Clone", point, [], new MemberModifiers { Accessibility = Accessibility.Public, IsPure = true })
        {
            DeclaringType = point,
            IsDerivedClone = derived,
            Body = HandBuiltModel.Block(new ReturnStatement(new NewExpression(HandBuiltModel.Node(), point, [], made, [], []), point)),
        };
        point.MethodsList.Add(clone);

        var p = new LocalVariable("p", point) { Parameter = new Parameter("p", point) };
        var c = new LocalVariable("c", point);
        var copied = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(p), "Clone", point), [], point, clone, []);
        var sum = new BinaryExpression(HandBuiltModel.Node(), Read(c, x), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1L), integer);
        var bump = new Method("Bump", integer, [p.Parameter], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsPure = true })
        {
            DeclaringType = probe,
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(c, copied),
                new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(37), Read(c, x), sum, integer)),
                new ReturnStatement(Read(c, x), integer)),
        };
        probe.MethodsList.Add(bump);

        return model.Analyze(new PurityAnalyzer(), bump.Body, [point, probe], probe, bump);
    }

    private MemberAccessExpression Read(LocalVariable local, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), field.Name, integer, member: new FieldResult(field, point, []));
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}