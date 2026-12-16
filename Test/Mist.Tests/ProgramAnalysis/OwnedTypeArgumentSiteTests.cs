using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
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
public sealed class OwnedTypeArgumentSiteTests
{
    private readonly DeclarationFragments f = new();
    private readonly ClassType engine;
    private readonly ClassType list;

    public OwnedTypeArgumentSiteTests()
    {
        engine = f.Class("Engine");
        engine.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        engine.FieldsList.Add(new Field("Rpm", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = engine });
        list = f.Class("List");
        _ = DeclarationFragments.Parameter(list, list.Scope, "T");
    }

    [Fact]
    public void AClosingIsReportedOnceWhereItIsWritten()
    {
        f.Built.Model.ConstructorConstraintClosures.RecordType(list, [engine], HandBuiltModel.Node(37));

        var finding = Assert.Single(Run());
        Assert.Equal("MIST0536", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
        Assert.Contains("'T' with the owned type 'Engine'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosingOutsideTheSourceIsLeftToItsOwnCompilation()
    {
        f.Built.Model.ConstructorConstraintClosures.RecordType(list, [engine], HandBuiltModel.Node(37, "elsewhere.mist"));

        Assert.Empty(Run());
    }

    [Fact]
    public void AnAliasUseIsJudgedByItsExpansionOnceThoughItClosesTwoParameters()
    {
        var alias = f.Alias("Either", engine);
        var first = new TypeParameter("A", 0, alias.Scope, alias);
        var second = new TypeParameter("B", 1, alias.Scope, alias);
        alias.TypeParametersList.AddRange([first, second]);
        alias.AliasedType = new ConstructedType(list, [new UnionType([first, second])]);
        f.Built.Model.ConstructorConstraintClosures.RecordType(alias, [engine, f.Built.Type("Int32")], HandBuiltModel.Node(37));

        Assert.Equal("MIST0536", Assert.Single(Run()).Number.Value);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.None, "MIST0536")]
    [InlineData(SubstructuralDiscipline.Linear, "MIST0536")]
    public void ACloneOfAGenericNewtypeIsJudgedByItsSourceAtEachUse(SubstructuralDiscipline discipline, string expected)
    {
        var bag = f.Class("Bag");
        _ = DeclarationFragments.Parameter(bag, bag.Scope, "T");
        var newtype = new Newtype("NBag", "Refusal", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>());
        var placeholder = new TypeParameter("T", 0, newtype.Scope, newtype);
        newtype.TypeParametersList.Add(placeholder);
        var clone = f.Class("NBag");
        clone.TypeParametersList.Add(placeholder);
        clone.CloneSource = bag;
        clone.CloneSourceType = new ConstructedType(bag, [placeholder]);
        var argument = engine;
        if(discipline != SubstructuralDiscipline.None)
        {
            argument = f.Class("Token");
            argument.Modifiers = DeclarationFragments.Public with { Discipline = discipline };
        }

        f.Built.Model.ConstructorConstraintClosures.RecordType(clone, [argument], HandBuiltModel.Node(37));

        var finding = Assert.Single(Run());
        Assert.Equal(expected, finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Theory]
    [InlineData("literal")]
    [InlineData("creation")]
    [InlineData("stackalloc")]
    public void AContainerAnExpressionBuildsOfAnOwnedValueIsRefusedAtTheExpression(string built)
    {
        var size = HandBuiltModel.Literal(f.Built.Type("Int32"), 2L);
        f.Root = Statement(built switch
        {
            "literal" => new ArrayLiteralExpression(HandBuiltModel.Node(37), engine, [], engine),
            "creation" => new ArrayCreationExpression(HandBuiltModel.Node(37), engine, size, engine),
            _ => new StackallocExpression(HandBuiltModel.Node(37), engine, size, engine),
        });

        var finding = Assert.Single(Run());
        Assert.Equal("MIST0538", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void AWrittenArrayIsJudgedWhereWrittenAndALiteralItTargetsIsNotJudgedAgain()
    {
        var array = f.Built.Type("Array<,>");
        f.Built.Model.CompositeApplications.Record(CompositeKind.Array, [engine], HandBuiltModel.Node(37));
        f.Root = Statement(new ArrayLiteralExpression(HandBuiltModel.Node(50), engine, [], new ConstructedType(array, [engine])) { IsTargetTyped = true });

        var finding = Assert.Single(Run());
        Assert.Equal("MIST0538", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void AWrittenFunctionTypeIsJudgedByEachPart()
    {
        f.Built.Model.CompositeApplications.Record(CompositeKind.Function, [engine, engine], HandBuiltModel.Node(37));

        Assert.Equal(["A function type's parameter", "A function type's result"], Run().Select(finding => finding.Message[..finding.Message.IndexOf(" cannot", StringComparison.Ordinal)]).Order());
    }

    [Theory]
    [InlineData("Task<>", false, "MIST0536")]
    [InlineData("Task<>", true, null)]
    [InlineData("ValueTask<>", false, null)]
    public void AnAsyncBlockClosesATaskResultWhenTheTargetDoesNotSupplyIt(string task, bool targeted, string? expected)
    {
        var block = new AsyncBlockExpression(HandBuiltModel.Node(37), HandBuiltModel.Block(), Task(task, engine), isValueTask: task == "ValueTask<>")
        {
            IsTargetTyped = targeted,
        };
        f.Root = Statement(block);

        Assert.Equal(expected, Run().SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(false, "MIST0536")]
    [InlineData(true, null)]
    public void TheAsyncFunctorsLiftIsAnInstantiationOfItsResultUnlessAWrittenTargetGaveIt(bool targeted, string? expected)
    {
        var operand = new LocalReferenceExpression(HandBuiltModel.Node(30), new LocalVariable("e", engine));
        f.Root = Statement(new AsyncExpression(HandBuiltModel.Node(37), operand, Task("Task<>", engine), isLift: true) { IsTargetTyped = targeted });

        Assert.Equal(expected, Run().SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void AnAsyncLambdaClosesATaskResultWhenItInfersIt(bool targeted, bool inferred, bool refused)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(37), [], null, HandBuiltModel.Block(), isStatic: false, new FunctionType([], Task("Task<>", engine)))
        {
            IsAsync = true,
            IsTargetTyped = targeted,
            ResultInferred = inferred,
        };
        f.Root = Statement(lambda);

        Assert.Equal(refused ? ["MIST0536"] : [], Run().Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnUntargetedLambdasResultIsAFunctionTypeItBuilds(bool targeted, bool refused)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(37), [], null, HandBuiltModel.Block(), isStatic: false, new FunctionType([], engine)) { IsTargetTyped = targeted };
        f.Root = Statement(lambda);

        AssertOnly(refused ? "MIST0538" : null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExtensionBlockClosedByItsReceiverIsAnInstantiation(bool functionReference)
    {
        var block = new ExtensionBlock("payload", "Refusal", new Scope(null), null);
        var payload = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(payload);
        var closing = TypeSubstitution.ForParameters([payload], [engine]);
        var method = new Method("Wrap", engine, [], DeclarationFragments.Public) { ClosedBlock = block, BlockClosing = closing, DeclaringBlock = block };
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(30), new LocalVariable("e", engine));
        var at = HandBuiltModel.Node(37);
        f.Root = Statement(functionReference
            ? new FunctionReferenceExpression(at, receiver, method, new FunctionType([], f.Built.Type("Int32")))
            : new InvocationExpression(at, receiver, [], engine, method, []));

        var finding = Assert.Single(Run());
        Assert.Equal("MIST0536", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "MIST0536")]
    public void AnExtensionPropertyAppliesTheSelectedBlocksSlotRules(bool owned, string? expected)
    {
        var block = new ExtensionBlock("payload", "Refusal", new Scope(null), null);
        var payload = DeclarationFragments.Parameter(block, block.Scope, "T");
        var integer = f.Built.Type("Int32");
        var argument = owned ? engine : integer;
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(30), new LocalVariable("e", argument));
        var property = new Property("Size", integer, DeclarationFragments.Public);
        f.Root = Statement(new ExtensionPropertyAccessExpression(HandBuiltModel.Node(37), receiver, property, "Carrier", integer)
        {
            Block = block,
            BlockClosing = TypeSubstitution.ForParameters([payload], [argument]),
        });

        var finding = Run().SingleOrDefault();
        Assert.Equal(expected, finding?.Number.Value);
        Assert.Equal(owned ? 38 : null, finding?.Position().Start.Column);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnAssociatedTypeFilledWithAnOwnedValueIsAdmittedOnlyForAnOwnedImplementer(bool ownedImplementer, bool refused)
    {
        var producer = f.Abstract("IProducer");
        producer.TypeSlotsList.Add(new TypeSlot("Output", 0, producer.Scope, producer));
        var implementer = f.Class("Producer");
        implementer.BaseAbstractTypes.Add(producer);
        implementer.Modifiers = DeclarationFragments.Public with { IsOwned = ownedImplementer };
        var output = f.Class("Output", implementer);
        output.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        output.FieldsList.Add(new Field("N", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = output });

        AssertOnly(refused ? "MIST0536" : null);
    }

    [Fact]
    public void AnUntargetedLambdaCreatesAFunctionTypeWithItsParameterTypes()
    {
        var parameter = new LocalVariable("e", engine);
        var lambda = new LambdaExpression(HandBuiltModel.Node(37), [parameter], null, HandBuiltModel.Block(), isStatic: false,
            new FunctionType([engine], f.Built.Type("Int32")));
        f.Root = Statement(lambda);

        Assert.Contains("A function type's parameter", Assert.Single(Run()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AQualifiedAliasReadsEvenAnEnclosingArgumentThatHasAnOwnedConstraint()
    {
        var host = f.Class("Host<>");
        var parameter = DeclarationFragments.Parameter(host, host.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        var alias = f.Alias("Bag", new ConstructedType(list, [parameter]), host);
        var at = HandBuiltModel.Node(37);
        f.Built.Model.ConstructorConstraintClosures.RecordType(alias, [], at, new ConstructedType(host, [engine]));

        Assert.Equal("MIST0536", Assert.Single(Run()).Number.Value);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "MIST0536")]
    public void AnEnclosingOnlyAliasGetsTheSiteOfItsOwnClosing(bool isQualifier, string? expected)
    {
        var host = f.Abstract("IHost<>");
        var parameter = new TypeParameter("T", 0, host.Scope, host);
        host.TypeParametersList.Add(parameter);
        var implemented = f.Abstract("IMarker<>");
        implemented.TypeParametersList.Add(new TypeParameter("U", 0, implemented.Scope, implemented));
        var alias = f.Alias("Marker", new ConstructedType(implemented, [parameter]), host);
        var at = HandBuiltModel.Node(37);
        f.Built.Model.ConstructorConstraintClosures.MarkSite(at, ClosingSite.ImplementsList, engine);
        f.Built.Model.ConstructorConstraintClosures.RecordType(alias, [], at, new ConstructedType(host, [engine]), isQualifier: isQualifier);

        AssertOnly(expected);
    }

    [Theory]
    [InlineData(false, true, "MIST0536")]
    [InlineData(true, true, "MIST0536")]
    [InlineData(true, false, null)]
    public void AnErasedQualifierIsReportedAtTheAliasInstantiation(bool implements, bool owned, string? expected)
    {
        var outer = f.Abstract("IOuter<>");
        outer.TypeParametersList.Add(new TypeParameter("Qualifier", 0, outer.Scope, outer));
        var marker = f.Abstract("IMarker");
        var projection = f.Alias("Projection", marker);
        var placeholder = new TypeParameter("T", 0, projection.Scope, projection);
        projection.TypeParametersList.Add(placeholder);
        projection.SubstitutionApplications = [new SubstitutionTypeApplication(new ConstructedType(outer, [placeholder]), IsTarget: false)];
        var registry = f.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(outer, [placeholder], HandBuiltModel.Node(12), boundIn: projection.Scope);
        var at = HandBuiltModel.Node(37);
        if(implements)
        {
            registry.MarkSite(at, ClosingSite.ImplementsList, engine);
        }

        registry.RecordType(projection, [owned ? engine : f.Built.Type("Int32")], at);

        var finding = Run().SingleOrDefault();
        Assert.Equal(expected, finding?.Number.Value);
        if(finding is not null)
        {
            Assert.Equal(38, finding.Position().Start.Column);
            Assert.Contains("'Qualifier'", finding.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.None, "MIST0538")]
    [InlineData(SubstructuralDiscipline.Linear, "MIST0458")]
    public void AnArrayAliasIsJudgedOnceAtItsClosing(SubstructuralDiscipline discipline, string expected)
    {
        engine.Modifiers = engine.Modifiers with { Discipline = discipline };
        var array = f.Built.Type("Array<,>");
        _ = DeclarationFragments.Parameter(array, array.Scope, "Element");
        _ = DeclarationFragments.Parameter(array, array.Scope, "Length");
        var alias = f.Alias("Buffer", engine);
        var parameter = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);
        alias.AliasedType = new ConstructedType(array, [parameter, f.Built.Interner.GetOrCreateUnknownValue(f.Built.Type("Int32"))]);
        var at = HandBuiltModel.Node(37);
        f.Built.Model.ConstructorConstraintClosures.RecordType(alias, [engine], at);
        f.Built.Model.CompositeApplications.RecordClosing(alias.AliasedType, [parameter], [engine], at, boundIn: null);

        Assert.Equal(expected, Assert.Single(Run()).Number.Value);
    }

    private void AssertOnly(string? expected)
    {
        Assert.Equal(expected is null ? [] : [expected], Run().Select(finding => finding.Number.Value));
    }

    private IReadOnlyList<Diagnostic> Run()
    {
        return f.Run(new OwnedTypeArgumentAnalyzer());
    }

    private IMistType Task(string name, IMistType result)
    {
        var task = f.Built.Type(name);
        if(task.TypeParametersList.Count == 0)
        {
            var parameter = new TypeParameter("TResult", 0, task.Scope, task);
            task.TypeParametersList.Add(parameter);
            task.Modifiers = DeclarationFragments.Public with
            {
                IsIntrinsic = true,
                Discipline = name == "ValueTask<>" ? SubstructuralDiscipline.Linear : SubstructuralDiscipline.Relevant,
            };
        }

        return new ConstructedType(task, [result]);
    }

    private static ExpressionStatement Statement(Expression expression)
    {
        return new ExpressionStatement(expression);
    }
}