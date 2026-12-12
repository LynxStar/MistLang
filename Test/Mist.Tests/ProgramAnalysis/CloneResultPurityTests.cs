using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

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

    [Theory]
    [InlineData(Copy.Call)]
    [InlineData(Copy.Clone)]
    [InlineData(Copy.Conversion)]
    [Trait("Tier", "2")]
    public void ADerivedCloneThatIsNotOwnedGivesTheScopeItsOwnObject_SoAPureBodyMayChangeIt(Copy form)
    {
        Assert.DoesNotContain(Bump(Returns.Derived, form, published: false), finding => finding.Number.Value == Writes);
    }

    [Theory]
    [InlineData(Copy.Call)]
    [InlineData(Copy.Clone)]
    [InlineData(Copy.Conversion)]
    [Trait("Tier", "2")]
    public void AWrittenCloneWhoseSignatureNoCheckHasPublishedIsNotCounted_SoChangingItsResultIsAWrite(Copy form)
    {
        Assert.Contains(Bump(Returns.Construction, form, published: false), finding => finding.Number.Value == Writes);
    }

    [Theory]
    [InlineData(Copy.Call)]
    [InlineData(Copy.Clone)]
    [InlineData(Copy.Conversion)]
    [Trait("Tier", "3")]
    public void AWrittenCloneTheCheckProvedFreshGivesTheScopeItsOwnObject_SoAPureBodyMayChangeIt(Copy form)
    {
        Assert.DoesNotContain(Bump(Returns.Construction, form, published: true), finding => finding.Number.Value == Writes);
    }

    [Theory]
    [InlineData(Copy.Call)]
    [InlineData(Copy.Clone)]
    [InlineData(Copy.Conversion)]
    [Trait("Tier", "3")]
    public void AWrittenCloneThatHandsBackItsReceiverIsNotCounted_SoChangingItsResultIsAWrite(Copy form)
    {
        Assert.Contains(Bump(Returns.Receiver, form, published: true), finding => finding.Number.Value == Writes);
    }

    public enum Copy
    {
        Call,
        Clone,
        Conversion,
    }

    public enum Returns
    {
        Derived,
        Construction,
        Receiver,
    }

    // pure int Bump(Point p) { var c = p.Clone(); c.X = c.X + 1; return c.X; }, with the copy made by a call of
    // Clone(), by an inserted clone, or by a conversion that clones through Clone().
    private IReadOnlyList<Diagnostic> Bump(Returns returns, Copy form, bool published)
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
            IsDerivedClone = returns == Returns.Derived,
            Body = HandBuiltModel.Block(new ReturnStatement(
                returns == Returns.Receiver ? new ThisExpression(HandBuiltModel.Node(), point) : new NewExpression(HandBuiltModel.Node(), point, [], made, [], []),
                point)),
        };
        point.MethodsList.Add(clone);

        var p = new LocalVariable("p", point) { Parameter = new Parameter("p", point) };
        var c = new LocalVariable("c", point);
        var conversion = new CastOperator(point, new Parameter("value", point), false, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsPure = true })
        {
            DeclaringType = point,
            ClonesThrough = clone,
        };
        Expression copied = form switch
        {
            Copy.Clone => new CloneExpression(HandBuiltModel.Node(), Ref(p)),
            Copy.Conversion => new CastExpression(HandBuiltModel.Node(), Ref(p), point, [new ConversionFunction(conversion, point, point)], point),
            _ => new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(p), "Clone", point), [], point, clone, []),
        };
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

        if(!published)
        {
            return model.Analyze(new PurityAnalyzer(), bump.Body, [point, probe], probe, bump);
        }

        using(FlowGraphs.Enter(model.Model))
        {
            SourceRoot[] roots = [new(made.Body, point, MistAssembly.Synthetic, made), new(clone.Body, point, MistAssembly.Synthetic, clone), new(bump.Body, probe, MistAssembly.Synthetic, bump)];
            _ = OwnershipResults.Of(new AnalysisScope([point, probe], roots, [], []), model.Interner, new CloneDerivation([point, probe]), _ => Promise.None);

            return model.Analyze(new PurityAnalyzer(), bump.Body, [point, probe], probe, bump);
        }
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