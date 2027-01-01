using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ClonableNewtypeConversionDecisionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Jaguar", null, false)]
    [InlineData("Jaguar", null, true)]
    [InlineData("IntCell", "Int32", false)]
    [InlineData("IntCell", "Int32", true)]
    [InlineData("Celled", "Int32", false)]
    [InlineData("Celled", "String", false, true)]
    [InlineData("Celled", "String", true)]
    [InlineData("Chain", null, false)]
    [InlineData("Chain", null, true, true)]
    [InlineData("Twig", "Int32", false)]
    [InlineData("Twig", "Int32", true, true)]
    [InlineData("Step", null, false)]
    [InlineData("Step", null, true)]
    public void ACastRunningAClonableSourcesClone_IsAdmittedEitherWay(string family, string? closing, bool toSource, bool constructs = false)
    {
        var fixture = new ClonableCastModel(family, closing);
        var cast = fixture.Cast(toSource, operand: constructs ? fixture.ConstructOperand(toSource) : null);

        Assert.Empty(fixture.Built.Analyze(new CastAnalyzer(), cast));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Chain", false)]
    [InlineData("Chain", true)]
    [InlineData("Twig", false)]
    [InlineData("Twig", true)]
    [InlineData("Step", false)]
    [InlineData("Step", true)]
    public void ACloneOfTheOperandWithinAConversion_IsThatConversionAndIsNotJudgedAgainstItself(string family, bool toSource)
    {
        var fixture = new ClonableCastModel(family);
        var built = fixture.Built;
        var node = HandBuiltModel.Node(40);
        var source = toSource ? fixture.Clone : fixture.Source;
        var target = toSource ? fixture.Source : fixture.Clone;
        var pattern = family == "Twig";
        var sourceType = ownType(source);
        var targetType = ownType(target);
        var copy = new Method("Clone", targetType, [], DeclarationFragments.Public) { DeclaringType = target };
        var into = new CastOperator(targetType, new Parameter("value", sourceType), false, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = fixture.Clone,
            ClonesThrough = copy,
        };
        var operand = optional(sourceType);
        var result = optional(targetType);
        var element = pattern ? (IMistType)Assert.Single(source.TypeParametersList) : built.Type("Int32");
        var targetElement = pattern ? Assert.Single(target.TypeParametersList) : element;
        var self = new ThisExpression(node, sourceType);
        var item = readSlot("Item", element);
        var next = readSlot("Next", operand);
        var bound = new LocalVariable("next", sourceType) { IsPatternBound = true };
        var recursive = new CastExpression(node, pattern ? new LocalReferenceExpression(node, bound) : next,
            targetType, [new ConversionFunction(into, sourceType, targetType)], pattern ? targetType : result)
        {
            IsConditional = !pattern,
        };
        var constructor = new Constructor(target.Name, targetType, [new Parameter("item", targetElement), new Parameter("next", result)], DeclarationFragments.Public)
        {
            DeclaringType = target,
        };
        var copied = construct(recursive);
        var end = new LocalVariable("end", result);
        var body = pattern
            ? HandBuiltModel.Block(new IfStatement(
                new IsPatternExpression(node, next, new TypeTestPattern(node, sourceType, bound), built.Type("Boolean")),
                HandBuiltModel.Block(copied), null, conditionBinds: true),
                new LocalDeclarationStatement(end, new VoidLiteralExpression(node, VoidReading.Absence, result)),
                construct(new LocalReferenceExpression(node, end)))
            : HandBuiltModel.Block(copied);

        Assert.Empty(built.Analyze(new CastAnalyzer(), body, owner: fixture.Clone, member: into));

        IMistType ownType(ClassType owner)
        {
            return pattern ? built.Interner.GetOrCreateConstructedType(owner, owner.TypeParametersList) : owner;
        }

        IMistType optional(IMistType type)
        {
            return built.Interner.GetOrCreateUnionType([type, built.Type("Void")]);
        }

        ReturnStatement construct(Expression tail)
        {
            return new ReturnStatement(new NewExpression(node, targetType, [item, tail], constructor, [], [targetElement, result]), targetType);
        }

        MemberAccessExpression readSlot(string name, IMistType type)
        {
            if(family == "Step")
            {
                var property = new Property(name, type, DeclarationFragments.Public)
                {
                    DeclaringType = source,
                    Getter = new PropertyAccessor { IsAuto = true },
                };
                source.PropertiesList.Add(property);
                return new MemberAccessExpression(node, self, name, type, member: new PropertyResult(property, sourceType, []));
            }

            var field = new Field(name, type, default, DeclarationFragments.Public) { DeclaringType = source };
            source.FieldsList.Add(field);
            return new MemberAccessExpression(node, self, name, type, member: new FieldResult(field, sourceType, []));
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Jaguar", null, false)]
    [InlineData("Celled", "Int32", false)]
    [InlineData("Step", null, true)]
    public void AnImplicitCopyCannotCallAnExplicitConversion(string family, string? closing, bool toSource)
    {
        var fixture = new ClonableCastModel(family, closing);
        var cast = fixture.Cast(toSource);

        var declaration = HandBuiltRefinements.Need(cast.Operand, cast.TargetType);
        var finding = Assert.Single(fixture.Built.Analyze(new AssignabilityAnalyzer(), HandBuiltModel.Block(declaration)));

        Assert.Equal("MIST0158", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Actor", false)]
    [InlineData("Actor", true, true)]
    [InlineData("Margay", false)]
    public void ASourceWithoutItsOwnCopyCannotBeCast(string family, bool toSource, bool constructs = false)
    {
        var fixture = new ClonableCastModel(family);
        var cast = fixture.Cast(toSource, select: false, operand: constructs ? fixture.ConstructOperand(toSource) : null);

        var finding = Assert.Single(fixture.Built.Analyze(new CastAnalyzer(), cast));

        Assert.Equal("MIST0152", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "MIST0151")]
    [InlineData(true, "MIST0149")]
    public void AConversionDoesNotChangeTheArgumentsOfTheSource(bool toSource, string expected)
    {
        var fixture = new ClonableCastModel("Celled", "String");
        var to = toSource ? fixture.Close(fixture.Source, "Int32") : fixture.CloneType;
        var cast = fixture.Cast(toSource, select: !toSource,
            operandType: toSource ? fixture.CloneType : fixture.Close(fixture.Source, "Int32"), target: to);

        var finding = Assert.Single(fixture.Built.Analyze(new CastAnalyzer(), cast));

        Assert.Equal(expected, finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ACastWithARenamedMemberThatItsCloneCannotFillIsRefused(bool toSource)
    {
        var (cast, finding) = RefusedPuma(toSource);

        Assert.Equal("MIST0154", finding.Number.Value);
        Assert.Equal(cast.Node.Span.Start + 1, finding.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("is", "MIST0193")]
    [InlineData("as", "MIST0403")]
    public void ATypeTestBetweenACloneAndASourceThatDefinesItsOwnCopy_IsRefused(string operation, string expected)
    {
        var (_, tiger, jaguar) = TigerFamily();
        var finding = operation switch
        {
            "is" => PatternAnalyzer.TypeFinding(new TypeTestPattern(HandBuiltModel.Node(), tiger, null), jaguar, new HandBuiltModel().Interner),
            "as" => OperatorBinder.AsFinding(jaguar, tiger),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        Assert.Equal(expected, finding?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACloneTestedAgainstItsRenamedBase_IsAdmitted()
    {
        var (cat, _, jaguar) = TigerFamily();
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), cat, null);
        Assert.Null(PatternAnalyzer.TypeFinding(pattern, jaguar, new HandBuiltModel().Interner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefusedConversion_NamesTheMemberThatBlocksIt()
    {
        var (_, finding) = RefusedPuma(toSource: false);

        Assert.Contains("'Puma.Clone' with a 'Lion' as this", finding.Message);
        Assert.Contains("at 'Mate'", finding.Message);
    }

    private static (CastExpression Cast, Diagnostic Finding) RefusedPuma(bool toSource)
    {
        var fixture = new ClonableCastModel("Puma");
        var cast = fixture.Cast(toSource);
        var operation = Assert.IsType<CastOperator>(cast.Operator);
        var declaring = (MemberType)cast.Operand.Type;
        var mate = new Field("Mate", declaring, default, DeclarationFragments.Public) { DeclaringType = declaring };
        var node = HandBuiltModel.Node(20);
        var retainedRead = new FieldReferenceExpression(node, mate);
        var target = (MemberType)cast.TargetType;
        var targetField = new Field("Mate", target, default, DeclarationFragments.Public) { DeclaringType = target };
        var initializer = new ObjectInitializerAssignment(node, "Mate", retainedRead, target,
            member: new FieldResult(targetField, target, []));
        var creation = new NewExpression(HandBuiltModel.Node(10), target, [], null, [initializer], []);
        var body = HandBuiltModel.Block(new ReturnStatement(creation, target));
        var failed = DiagnosticFixtures.Occurrence("MIST0157", DiagnosticSeverity.Error, PipelineStage.Analysis, "Mate cannot be converted",
            new SourceRange(new SourceIdentity(((ParsedOrigin)node.Origin!).Source), node.Span.Start, node.Span.Length));
        var root = new SourceRoot(body, operation.DeclaringType, MistAssembly.Synthetic, operation);
        var refusals = CloneConversionRefusals.Judge([root], _ => [failed]);
        var analyzer = new CastAnalyzer();
        var diagnostics = new DiagnosticBag();
        var context = fixture.Built.Context(analyzer, diagnostics, cast, conversionRefusals: refusals);
        analyzer.Analyze(context);
        return (cast, Assert.Single(diagnostics.ToImmutableArray()));
    }

    private static (ClassType Cat, ClassType Tiger, ClassType Jaguar) TigerFamily()
    {
        var cat = HandBuiltModel.Class("Cat");
        var tiger = HandBuiltModel.Class("Tiger", cat);
        var jaguar = HandBuiltModel.Class("Jaguar", cat);
        jaguar.CloneSource = tiger;
        jaguar.CloneSourceType = tiger;
        foreach(var (owner, source, target) in new[] { (jaguar, tiger, jaguar), (tiger, jaguar, tiger) })
        {
            var clone = new Method("Clone", owner, [], DeclarationFragments.Public) { DeclaringType = owner };
            owner.MethodsList.Add(clone);
            jaguar.CastOperatorsList.Add(new CastOperator(target, new Parameter("value", source), false, DeclarationFragments.Public)
            { DeclaringType = jaguar, ClonesThrough = clone });
        }

        return (cat, tiger, jaguar);
    }
}