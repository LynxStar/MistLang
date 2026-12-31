using System.Collections.Immutable;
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
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ClonableConversionPrograms
{
    private const string Types = """
        public class Cat
        {
            protected int lives;

            public Cat() { this.lives = 9; }
        }

        public class Tiger : Cat, IClonable<Tiger>
        {
            private static int made = 0;
            private int stripes;

            public string Name { get; set; }

            public Tiger(string name, int stripes) : base()
            {
                this.Name = name;
                this.stripes = stripes;
            }

            public Tiger Clone()
            {
                made = made + 1;
                return new Tiger(Name, lives) { stripes = this.stripes };
            }
        }

        public class Lion : IClonable<Lion>
        {
            public Lion? Mate;

            public Lion() { }

            public Lion Clone()
            {
                return new Lion { Mate = Mate };
            }
        }

        public class Feline : IClonable<Feline>
        {
            public Feline() { }

            public Feline Clone() { return new Feline(); }
        }

        public class Ocelot : Feline
        {
            public Ocelot() : base() { }
        }

        public class Entity
        {
            public Ocelot? Pet;

            public Entity() { }
        }

        public class Cell<T> : IClonable<Cell<T>>
        {
            private static int made = 0;
            private T content;

            public Cell(T content) { this.content = content; }

            public Cell<T> Clone()
            {
                made = made + 1;
                return new Cell<T>(content);
            }
        }

        public class Link : IClonable<Link>
        {
            public int Item;
            public Link? Next;

            public Link(int item, Link? next)
            {
                this.Item = item;
                this.Next = next;
            }

            public Link Clone()
            {
                return new Link(this.Item, this.Next?.Clone());
            }
        }

        public class Branch<T> : IClonable<Branch<T>>
        {
            public T Item;
            public Branch<T>? Next;

            public Branch(T item, Branch<T>? next)
            {
                this.Item = item;
                this.Next = next;
            }

            public Branch<T> Clone()
            {
                if(this.Next is Branch<T> next)
                {
                    return new Branch<T>(this.Item, next.Clone());
                }

                Branch<T>? end = void;
                return new Branch<T>(this.Item, end);
            }
        }

        public readonly class Rung : IClonable<Rung>
        {
            public int Item { get; }
            public Rung? Next { get; }

            public Rung(int item, Rung? next)
            {
                this.Item = item;
                this.Next = next;
            }

            public Rung Clone()
            {
                return new Rung(this.Item, this.Next?.Clone());
            }
        }

        public type IntCell = new Cell<int>;
        public type Celled<C> = new Cell<C>;
        public type Jaguar = new Tiger;
        public type Lynx = new Jaguar;
        public type Puma = new Lion;
        public type Margay = new Ocelot;
        public type Actor = new Entity;
        public type Chain = new Link;
        public type Twig<T> = new Branch<T>;
        public type Step = new Rung;
        """;

    private const string Locals = """
        var tiger = new Tiger("Shere", 3);
        var jaguar = new Jaguar("Bagheera", 4);
        var lion = new Lion();
        var puma = new Puma();
        var ocelot = new Ocelot();
        var entity = new Entity();
        var cell = new Cell<int>(1);
        var intCell = new IntCell(2);
        var celled = new Celled<string>("c");
        Link? noLink = void;
        var link = new Link(1, noLink);
        Branch<int>? noBranch = void;
        var branch = new Branch<int>(1, noBranch);
        Rung? noRung = void;
        var rung = new Rung(1, noRung);
        var step = new Step(1, void);
        """;

    private readonly Lazy<ProgramModelClass> declarations = new(() =>
    {
        var model = Build("", out var diagnostics);
        Assert.Empty(Errors(diagnostics));
        return model;
    });
    internal ProgramModelClass Declarations => declarations.Value;

    internal static ProgramModelClass Build(string statement, out ImmutableArray<Diagnostic> diagnostics)
    {
        return StandardModelProbe.Build(Locals + statement, out diagnostics, Types);
    }

    private static IEnumerable<Diagnostic> Errors(IEnumerable<Diagnostic> diagnostics)
    {
        return diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }
}

public sealed class ClonableNewtypeConversionDecisionTests(ClonableConversionPrograms programs) : IClassFixture<ClonableConversionPrograms>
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

    // IsCalled belongs to the operator definition, so each marking assertion binds its cast in isolation.
    [Fact]
    [Trait("Tier", "3")]
    public void ACastToTheNewtype_RunsTheNewtypesCloneWithTheSourceAsThis()
    {
        var cast = Assert.IsType<CastExpression>(LastLocal(ClonableConversionPrograms.Build("var entered = (Jaguar)tiger;", out _)).Initializer);
        var conversion = Assert.IsType<CastOperator>(cast.Operator);

        Assert.Equal("Probe.Jaguar", conversion.ClonesThrough?.DeclaringType?.FullyQualifiedName);
        Assert.Equal("Probe.Tiger", conversion.SourceParameter.Type.FullyQualifiedName);
        Assert.True(conversion.IsCalled);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void ACastToAnInstanceOfAGenericNewtype_RunsTheNewtypesCloneTypedAtThatInstance()
    {
        var cast = Assert.IsType<CastExpression>(LastLocal(ClonableConversionPrograms.Build("var entered = (Celled<int>)cell;", out _)).Initializer);
        var conversion = Assert.IsType<CastOperator>(cast.Operator);

        Assert.Equal("Probe.Celled<>", conversion.ClonesThrough?.DeclaringType?.FullyQualifiedName);
        Assert.Equal("Probe.Celled<C>", conversion.TargetType.FullyQualifiedName);
        Assert.Equal("Probe.Cell<C>", conversion.SourceParameter.Type.FullyQualifiedName);
        Assert.Equal("Probe.Celled<Int32>", cast.Type.FullyQualifiedName);
        Assert.True(conversion.IsCalled);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void ACloneOfAClone_ConvertsWithItsImmediateSourceByEachSidesOwnClone()
    {
        var model = programs.Declarations;

        var lynx = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Lynx"]);
        var into = lynx.CastOperatorsList.Single(conversion => conversion.TargetType.FullyQualifiedName == "Probe.Lynx");
        var outOf = lynx.CastOperatorsList.Single(conversion => conversion.TargetType.FullyQualifiedName == "Probe.Jaguar");

        Assert.Equal("Probe.Jaguar", lynx.CloneSourceType?.FullyQualifiedName);
        Assert.Equal("Probe.Tiger", lynx.CloneSource?.FullyQualifiedName);
        Assert.Equal(2, lynx.CastOperatorsList.Count);
        Assert.Equal("Probe.Jaguar", into.SourceParameter.Type.FullyQualifiedName);
        Assert.Equal("Probe.Lynx", into.ClonesThrough?.DeclaringType?.FullyQualifiedName);
        Assert.Equal("Probe.Jaguar", outOf.ClonesThrough?.DeclaringType?.FullyQualifiedName);
        Assert.Equal("Probe.Jaguar", Assert.IsType<ReturnStatement>(outOf.Body!.Statements[^1]).Value!.Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AStaticTheCloneReads_IsTheBodysOwnTypesNotTheOperands()
    {
        var model = programs.Declarations;
        var jaguar = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Jaguar"]);
        var toTiger = jaguar.CastOperatorsList.Single(conversion => conversion.TargetType.FullyQualifiedName == "Probe.Tiger");
        var counter = Assert.IsType<ExpressionStatement>(toTiger.Body!.Statements[0]).Expression;
        var assignment = Assert.IsType<AssignmentExpression>(counter);

        Assert.Equal("Probe.Tiger", Assert.IsType<FieldReferenceExpression>(assignment.Target).Field.DeclaringType?.FullyQualifiedName);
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

    private static LocalDeclarationStatement LastLocal(ProgramModelClass model)
    {
        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");

        return run.Body!.Statements.OfType<LocalDeclarationStatement>().Last();
    }
}