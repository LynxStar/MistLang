// Tier 2 (Functional): ownership, lease, escape, discipline, tier and readonly rules judge hand-built fragments.

using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnershipRefusalTests
{
    public static TheoryData<string, SubstructuralDiscipline, string> DisciplinedMoves
    {
        get
        {
            var cases = new TheoryData<string, SubstructuralDiscipline, string>();
            foreach(var shape in new[] { "struct", "ref-struct", "constructed-struct", "class" })
            {
                foreach(var discipline in new[] { SubstructuralDiscipline.Linear, SubstructuralDiscipline.Affine })
                {
                    foreach(var operation in new[] { "initialize", "assign", "owned-argument", "owned-receiver", "owned-field", "drop" })
                    {
                        cases.Add(shape, discipline, operation);
                    }
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, SubstructuralDiscipline> DisciplinedShapes
    {
        get
        {
            var cases = new TheoryData<string, SubstructuralDiscipline>();
            foreach(var shape in new[] { "struct", "ref-struct", "constructed-struct", "class" })
            {
                cases.Add(shape, SubstructuralDiscipline.Linear);
                cases.Add(shape, SubstructuralDiscipline.Affine);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(DisciplinedMoves))]
    public void ADisciplinedMoveRefusesTheNextMemberReadAtItsUse(string shape, SubstructuralDiscipline discipline, string operation)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue(shape, discipline);
        var source = f.Local("source", type);
        var destination = f.Local("destination", type, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(source, LifetimeFragments.Fresh(type)), f.MoveValue(operation, source, destination), LifetimeFragments.Run(f.Count(source)));
        var diagnostic = Assert.Single(f.AnalyzeMoves(body, type));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Contains("'source'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueReplacedIntoASlotIsMovedThere(bool replacedAgain)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var source = f.Local("source", type, OwnershipKind.Owned);
        var slot = f.Local("slot", type, OwnershipKind.Owned);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(slot), LifetimeFragments.Ref(source), type);
        Expression after = replacedAgain
            ? new ReplaceExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(slot), new LocalReferenceExpression(HandBuiltModel.Node(37), source), type)
            : f.Count(source);
        var body = HandBuiltModel.Block(
            LifetimeFragments.Declare(source, LifetimeFragments.Fresh(type)), LifetimeFragments.Declare(slot, LifetimeFragments.Fresh(type)),
            LifetimeFragments.Run(replace), LifetimeFragments.Run(after));

        var diagnostic = Assert.Single(f.AnalyzeMoves(body, type));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [MemberData(nameof(DisciplinedShapes))]
    public void AMovedDisciplinedBindingRefusesAMemberWrite(string shape, SubstructuralDiscipline discipline)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue(shape, discipline);
        var source = f.Local("source", type);
        var destination = f.Local("destination", type, OwnershipKind.Owned);
        var write = new AssignmentExpression(HandBuiltModel.Node(37), f.Count(source), HandBuiltModel.Literal(f.Int32, 2), f.Int32);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(source, LifetimeFragments.Fresh(type)), LifetimeFragments.Declare(destination, LifetimeFragments.Ref(source)), LifetimeFragments.Run(write));
        var diagnostic = Assert.Single(f.AnalyzeMoves(body, type));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [MemberData(nameof(DisciplinedShapes))]
    public void AMovedDisciplinedBindingRefusesAnotherPass(string shape, SubstructuralDiscipline discipline)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue(shape, discipline);
        var source = f.Local("source", type);
        var destination = f.Local("destination", type, OwnershipKind.Owned);
        var take = new Method("Take", f.Void, [LifetimeFragments.Owned("value", type)], new MemberModifiers { IsStatic = true });
        var use = new LocalReferenceExpression(HandBuiltModel.Node(37), source);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(source, LifetimeFragments.Fresh(type)), LifetimeFragments.Declare(destination, LifetimeFragments.Ref(source)), LifetimeFragments.Run(f.Call(take, use)));
        var diagnostic = Assert.Single(f.AnalyzeMoves(body, type));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [MemberData(nameof(DisciplinedShapes))]
    public void AReadAndAViewBeforeAMoveAndAReadAfterReplacementAreAdmitted(string shape, SubstructuralDiscipline discipline)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue(shape, discipline);
        var source = f.Local("source", type);
        var destination = f.Local("destination", type, OwnershipKind.Owned);
        var view = new Method("View", f.Void,
            [new Parameter("value", type, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted))],
            new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(
            LifetimeFragments.Declare(source, LifetimeFragments.Fresh(type)), LifetimeFragments.Run(f.Count(source)), LifetimeFragments.Run(f.Call(view, LifetimeFragments.Ref(source))), LifetimeFragments.Run(f.Count(source)),
            LifetimeFragments.Declare(destination, LifetimeFragments.Ref(source)), LifetimeFragments.Run(LifetimeFragments.Assign(source, LifetimeFragments.Fresh(type))), LifetimeFragments.Run(f.Count(source)));

        Assert.Empty(f.AnalyzeMoves(body, type));
    }

    [Theory]
    [InlineData("struct", SubstructuralDiscipline.None)]
    [InlineData("ref-struct", SubstructuralDiscipline.None)]
    [InlineData("constructed-struct", SubstructuralDiscipline.None)]
    [InlineData("struct", SubstructuralDiscipline.Relevant)]
    [InlineData("ref-struct", SubstructuralDiscipline.Relevant)]
    [InlineData("constructed-struct", SubstructuralDiscipline.Relevant)]
    public void OrdinaryAndRelevantStructCopiesStayAdmitted(string shape, SubstructuralDiscipline discipline)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue(shape, discipline);
        var source = f.Local("source", type);
        var destination = f.Local("destination", type);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(source, LifetimeFragments.Fresh(type)), LifetimeFragments.Declare(destination, LifetimeFragments.Ref(source)), LifetimeFragments.Run(f.Count(source)), LifetimeFragments.Run(f.Count(destination)));

        Assert.Empty(f.AnalyzeMoves(body, type));
    }

    [Theory]
    [InlineData("struct", SubstructuralDiscipline.Linear, "literal", true)]
    [InlineData("struct", SubstructuralDiscipline.Linear, "creation", true)]
    [InlineData("struct", SubstructuralDiscipline.Affine, "literal", true)]
    [InlineData("struct", SubstructuralDiscipline.Affine, "creation", true)]
    [InlineData("class", SubstructuralDiscipline.Linear, "literal", true)]
    [InlineData("class", SubstructuralDiscipline.Affine, "creation", true)]
    [InlineData("constructed-struct", SubstructuralDiscipline.Linear, "literal", true)]
    [InlineData("ref-struct", SubstructuralDiscipline.Linear, "literal", false)]
    [InlineData("struct", SubstructuralDiscipline.Relevant, "literal", false)]
    [InlineData("struct", SubstructuralDiscipline.Relevant, "creation", false)]
    [InlineData("struct", SubstructuralDiscipline.None, "literal", false)]
    [InlineData("class", SubstructuralDiscipline.None, "creation", false)]
    public void AnArrayOfLinearOrAffineElementsIsRefusedAtTheArray(string shape, SubstructuralDiscipline discipline, string creation, bool refused)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue(shape, discipline);
        var source = f.Local("source", type);
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [type]);
        Expression made = creation == "literal"
            ? new ArrayLiteralExpression(HandBuiltModel.Node(37), type, [LifetimeFragments.Ref(source)], array)
            : new ArrayCreationExpression(HandBuiltModel.Node(37), type, HandBuiltModel.Literal(f.Int32, 1), array);
        var diagnostics = f.Model.Analyze(new OwnedTypeArgumentAnalyzer(), HandBuiltModel.Block(LifetimeFragments.Declare(source, LifetimeFragments.Fresh(type)), LifetimeFragments.Run(made)));

        if(!refused)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("MIST0458", diagnostic.Number.Value);
        Assert.Contains($"cannot hold {DisciplineAnalyzer.Display(discipline)} elements", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [MemberData(nameof(DisciplinedShapes))]
    public void ReturningADisciplinedValueLeavesItsSourceMoved(string shape, SubstructuralDiscipline discipline)
    {
        var f = new LifetimeFragments();
        var source = f.Local("source", f.DisciplinedValue(shape, discipline));
        var operand = LifetimeFragments.Ref(source);
        var returned = LifetimeFragments.Return(operand);
        var context = f.Model.Context(new OwnershipCheckAnalyzer(), new DiagnosticBag(), returned);
        var findings = Assert.Single(OwnershipResults.Of(context).Under(returned)).Found;
        var place = new Mist.ProgramAnalysis.Ownership.Place(source);
        var step = new FlowStep(FlowStepKind.Run, returned);
        var walk = new OwnershipWalk(next => UsesTable.Of(next, findings.View));
        var after = walk.Transfer(OwnershipState.Empty, step);

        Assert.Empty(findings.Rows);
        Assert.Same(operand, after.Moved[place]);
        Assert.Equal(place, OwnershipWalk.Judge(after, new Use(place, Holder.Owner, UseAction.Read, operand))?.Moved);
    }

    [Theory]
    [InlineData("affine-declared-owned", "MIST0239")]
    [InlineData("affine-field-in-relevant-container", "MIST0240")]
    [InlineData("field-assigned-in-readonly-method", "MIST0251")]
    [InlineData("field-assigned-in-readonly-type", "MIST0251")]
    [InlineData("field-assigned-on-readonly-parameter", "MIST0252")]
    [InlineData("lambda-captures-ref-struct", "MIST0269")]
    [InlineData("linear-field-in-affine-container", "MIST0240")]
    [InlineData("linear-field-in-unrestricted-container", "MIST0240")]
    [InlineData("owned-abstract", "MIST0236")]
    [InlineData("readonly-block-in-constructor-assigns-field", "MIST0255")]
    [InlineData("readonly-field-assigned-from-outside-the-type", "MIST0262")]
    [InlineData("readonly-field-assigned-outside-constructor", "MIST0262")]
    [InlineData("readonly-method-allocates-mutable", "MIST0260")]
    [InlineData("readonly-method-calls-mutable-method", "MIST0257")]
    [InlineData("readonly-method-calls-mutable-operator", "MIST0257")]
    [InlineData("readonly-method-coalesces-property", "MIST0259")]
    [InlineData("readonly-method-reads-mutable-indexer", "MIST0257")]
    [InlineData("readonly-method-sets-indexer-on-parameter", "MIST0259")]
    [InlineData("readonly-method-sets-property", "MIST0259")]
    [InlineData("readonly-method-writes-through-index", "MIST0256")]
    [InlineData("readonly-parameter-calls-mutable-method", "MIST0253")]
    [InlineData("readonly-parameter-sets-property", "MIST0254")]
    [InlineData("ref-on-class", "MIST0242")]
    [InlineData("ref-struct-as-type-argument", "MIST0244")]
    [InlineData("ref-struct-field-in-class", "MIST0243")]
    [InlineData("relevant-declared-owned", "MIST0239")]
    [InlineData("stack-span-returned-through-alias", "MIST0265")]
    [InlineData("stack-span-returned", "MIST0265")]
    [InlineData("task-field-in-unrestricted-container", "MIST0240")]
    [InlineData("unconstrained-type-parameter-field-in-linear-container", "MIST0241")]
    [InlineData("linear-argument-closing-a-generic-alias", "MIST0240")]
    [InlineData("linear-argument-closing-an-unconstrained-field", "MIST0240")]
    [InlineData("linear-argument-reaching-an-unconstrained-field-through-a-wrapper", "MIST0240")]
    public void ADeclarationFrameOrReadonlyRefusalKeepsItsDiagnostic(string shape, string expected)
    {
        Assert.Equal(expected, Assert.Single(RunNeutral(shape)).Number.Value);
    }

    [Theory]
    [InlineData("linear-argument-closing-an-unconstrained-field")]
    [InlineData("stack-span-returned")]
    [InlineData("field-assigned-in-readonly-method")]
    [InlineData("ref-struct-field-in-class")]
    public void ADeclarationFrameOrReadonlyRefusalPointsAtItsOrigin(string shape)
    {
        var diagnostic = Assert.Single(RunNeutral(shape));

        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("readonly-block-calls-mutable-method", "readonly block in method 'Tick'")]
    [InlineData("readonly-method-calls-mutable-method", "readonly method 'Peek'")]
    public void ARefusalNamesTheReadonlyScopeItWasMadeIn(string caseName, string scope)
    {
        var diagnostic = Assert.Single(ReadonlyFragments.Analyze(caseName));

        Assert.Equal("MIST0257", diagnostic.Number.Value);
        Assert.Contains($"from {scope}:", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadonlyMethodMaySetALocalIndexerOnWhatItOwns()
    {
        Assert.Empty(ReadonlyFragments.Analyze("readonly-method-sets-indexer-on-fresh-local"));
    }

    [Theory]
    [InlineData("plain-argument-closing-an-unconstrained-field")]
    [InlineData("linear-argument-closing-an-affine-constrained-field")]
    public void AllowedGenericClosuresHaveNoDisciplineRefusal(string shape)
    {
        Assert.Empty(OwnershipDeclarations.Analyze(shape));
    }

    private static IReadOnlyList<Diagnostic> RunNeutral(string shape)
    {
        if(shape.StartsWith("readonly-", StringComparison.Ordinal) || shape.StartsWith("field-assigned-", StringComparison.Ordinal))
        {
            return ReadonlyFragments.Analyze(shape);
        }

        if(shape != "lambda-captures-ref-struct" && !shape.StartsWith("stack-span-", StringComparison.Ordinal))
        {
            return OwnershipDeclarations.Analyze(shape);
        }

        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        if(shape == "lambda-captures-ref-struct")
        {
            var cursor = UsesFragments.Struct("Cursor", new MemberModifiers { IsRef = true });
            var local = new LocalVariable("cursor", cursor);
            var use = new LocalReferenceExpression(HandBuiltModel.Node(37), local);
            var lambda = new LambdaExpression(HandBuiltModel.Node(), [], use, null, false, model.Interner.GetOrCreateFunctionType([], cursor));
            return model.Analyze(new EscapeAnalyzer(), lambda);
        }

        var definition = UsesFragments.Struct("Span", new MemberModifiers { IsRef = true });
        var span = model.Interner.GetOrCreateConstructedType(definition, [integer]);
        var stack = new LocalVariable("stack", span);
        var allocation = new StackallocExpression(HandBuiltModel.Node(), integer, HandBuiltModel.Literal(integer, 4L), span);
        var statements = new List<Statement> { new LocalDeclarationStatement(stack, allocation) };
        if(shape == "stack-span-returned-through-alias")
        {
            var alias = new LocalVariable("alias", span);
            statements.Add(new LocalDeclarationStatement(alias, new LocalReferenceExpression(HandBuiltModel.Node(), stack)));
            stack = alias;
        }

        statements.Add(new ReturnStatement(new LocalReferenceExpression(HandBuiltModel.Node(37), stack), span));
        return model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block([.. statements]));
    }

    /// <summary>
    /// A linear local's release follows the executed path, so the lowering is only right if the rule
    /// admits these shapes and refuses a use after the move, which the rows above hold.
    /// </summary>
    [Fact]
    public void ALinearLocalConsumedAndReintroducedIsAdmitted()
    {
        var f = new LifetimeFragments();
        var t = f.Local("t");
        var a = f.Local("a");
        var bodies = new[]
        {
            HandBuiltModel.Block(LifetimeFragments.Declare(t, f.New(1)), f.If(HandBuiltModel.Block(LifetimeFragments.Run(LifetimeFragments.Drop(t))))),
            HandBuiltModel.Block(
                LifetimeFragments.Declare(t, f.New(1)),
                LifetimeFragments.Run(LifetimeFragments.Drop(t)),
                LifetimeFragments.Run(LifetimeFragments.Assign(t, f.New(2))),
                LifetimeFragments.Run(LifetimeFragments.Drop(t))),
            HandBuiltModel.Block(
                LifetimeFragments.Declare(t, f.New(0)),
                f.While(HandBuiltModel.Block(LifetimeFragments.Run(LifetimeFragments.Drop(t)), LifetimeFragments.Run(LifetimeFragments.Assign(t, f.New(1)))))),
            HandBuiltModel.Block(
                LifetimeFragments.Declare(a, f.New(1)),
                LifetimeFragments.Declare(t, f.New(2)),
                LifetimeFragments.Run(LifetimeFragments.Drop(t)),
                LifetimeFragments.Run(LifetimeFragments.Assign(t, LifetimeFragments.Ref(a))),
                LifetimeFragments.Run(LifetimeFragments.Drop(t))),
        };

        Assert.All(bodies, body => Assert.Empty(f.Model.Analyze(new OwnershipCheckAnalyzer(), body, [f.Token, f.Once, f.Sink])));
    }

    [Fact]
    public void ALocalGivenToAWithIsDroppedWhenTheBlockEnds()
    {
        var f = new LifetimeFragments();
        var t = f.Local("t");
        var once = f.Local("once", f.Once);
        var linear = HandBuiltModel.Block(
            LifetimeFragments.Declare(t, f.New(1)),
            LifetimeFragments.With(LifetimeFragments.Ref(t), HandBuiltModel.Block()),
            LifetimeFragments.Run(LifetimeFragments.Drop(t)));
        var affine = HandBuiltModel.Block(
            LifetimeFragments.Declare(once, f.New(2, f.Once)),
            LifetimeFragments.With(LifetimeFragments.Ref(once), HandBuiltModel.Block()),
            LifetimeFragments.Run(LifetimeFragments.Drop(once)));

        Assert.All(
            [linear, affine],
            body => Assert.Equal("MIST0227", Assert.Single(f.Model.Analyze(new OwnershipCheckAnalyzer(), body, [f.Token, f.Once, f.Sink])).Number.Value));
    }

    [Fact]
    public void ALocalGivenToAWithOrLentToItIsAdmittedWhereItIsStillHeld()
    {
        var f = new LifetimeFragments();
        var t = f.Local("t");
        var u = f.Local("u");
        var v = f.Local("v", ownership: OwnershipKind.Frozen);
        var bodies = new[]
        {
            HandBuiltModel.Block(
                LifetimeFragments.Declare(t, f.New(1)),
                LifetimeFragments.With(LifetimeFragments.Ref(t), HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Peek, LifetimeFragments.Ref(t)))))),
            HandBuiltModel.Block(
                LifetimeFragments.Declare(u, f.New(2)),
                HandBuiltModel.Block(
                    LifetimeFragments.Declare(v, LifetimeFragments.Ref(u)),
                    LifetimeFragments.With(LifetimeFragments.Ref(v), HandBuiltModel.Block())),
                LifetimeFragments.Run(LifetimeFragments.Drop(u))),
        };

        Assert.All(bodies, body => Assert.Empty(f.Model.Analyze(new OwnershipCheckAnalyzer(), body, [f.Token, f.Once, f.Sink])));
    }
}