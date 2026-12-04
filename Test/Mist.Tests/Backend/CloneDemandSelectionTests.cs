using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CloneDemandSelectionTests
{
    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void ACloneReachesEachCoalesceAndSwitchLeafThroughCastsAndIdentity(
        bool wrapCoalesce, bool wrapSwitch, bool? runs)
    {
        var model = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var common = new AbstractType("Copyable", "Probe", new Scope(null), null, null);
        common.MethodsList.Add(new Method("Clone", common, [], CloneFragments.Public) { DeclaringType = common });
        var voidType = model.Type("Void");
        var optional = new UnionType([common, voidType]);
        var left = Deriving("Left", common);
        var firstArm = Deriving("FirstArm", common);
        var lastArm = Deriving("LastArm", common);
        var unselected = Deriving("Unselected", common);
        var boolean = model.Type("Boolean");
        var first = new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true));
        var otherwise = new CatchAllPattern(node, boolean, null);
        var switched = new SwitchExpression(node, HandBuiltModel.Literal(boolean, true),
            [
                new SwitchArm(node, first, null, new CastExpression(node, reference("one", firstArm), common, [], common)),
                new SwitchArm(node, otherwise, null, new ImplicitConversionExpression(node, reference("two", lastArm), common, [])),
            ], common);
        var coalesced = new CoalesceExpression(node,
            new CastExpression(node, reference("left", new UnionType([left, voidType])), optional, [], optional),
            wrapSwitch ? new ResultIdentityExpression(node, switched) : switched, common);
        var source = new CastExpression(node,
            wrapCoalesce ? new ResultIdentityExpression(node, coalesced) : coalesced, common, [], common);
        var copy = new CloneExpression(node, source);
        var assembly = model.Model.AddSelfAssembly("Probe");
        var unit = new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", voidType, [], CloneFragments.Public)
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(copy)),
            },
        };
        unit.Types.AddRange([common, left, firstArm, lastArm, unselected]);
        assembly.CompilationUnits.Add(unit);

        using var demand = CloneDemand.Enter(model.Model, asked => ReferenceEquals(asked, copy) ? runs : null);

        Assert.Equal(runs != false, DerivedCloneEmitter.IsEmitted(left));
        Assert.Equal(runs != false, DerivedCloneEmitter.IsEmitted(firstArm));
        Assert.Equal(runs != false, DerivedCloneEmitter.IsEmitted(lastArm));
        Assert.False(DerivedCloneEmitter.IsEmitted(unselected));
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(copy, diagnostics);
        if(runs == false)
        {
            Assert.Equal(BodyEmitter.Render(source, diagnostics), emitted);
        }
        else
        {
            Assert.EndsWith(".Clone()", emitted, StringComparison.Ordinal);
        }

        LocalReferenceExpression reference(string name, MistType type)
        {
            return new LocalReferenceExpression(node, new LocalVariable(name, type));
        }
    }

    [Fact]
    public void ASkippedCloneKeepsTheParenthesesItsSelectionNeedsAsAnOperand()
    {
        var model = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var integer = model.Type("Int32");
        var optional = new UnionType([integer, model.Type("Void")]);
        var coalesce = new CoalesceExpression(node, new LocalReferenceExpression(node, new LocalVariable("maybe", optional)),
            new LocalReferenceExpression(node, new LocalVariable("fallback", integer)), integer);
        var sum = new BinaryExpression(node, new CloneExpression(node, coalesce), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1L), integer);
        using var demand = CloneDemand.Enter(model.Model, _ => false);

        Assert.Matches(@"^\(maybe \?\? fallback\) \+ 1$", BodyEmitter.Render(sum, new DiagnosticBag()));
    }

    private static ClassType Deriving(string name, AbstractType common)
    {
        var type = HandBuiltModel.OwnedClass(name);
        type.BaseAbstractTypes.Add(common);
        type.DerivedClone = new Method("Clone", type, [], CloneFragments.Public with { IsOwned = true })
        {
            DeclaringType = type,
            IsDerivedClone = true,
        };
        return type;
    }
}