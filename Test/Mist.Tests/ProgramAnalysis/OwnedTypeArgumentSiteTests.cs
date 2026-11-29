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
    [InlineData("Task<>", false, "MIST0600")]
    [InlineData("Task<>", true, "MIST0600")]
    [InlineData("ValueTask<>", false, null)]
    public void AnAsyncBlocksTaskIsJudgedByItsResultWhetherOrNotAWrittenTargetGaveIt(string task, bool targeted, string? expected)
    {
        var block = new AsyncBlockExpression(HandBuiltModel.Node(37), HandBuiltModel.Block(), Task(task, engine), isValueTask: task == "ValueTask<>")
        {
            IsTargetTyped = targeted,
        };
        f.Root = Statement(block);

        Assert.Equal(expected, RunWithAsyncResults().SingleOrDefault()?.Number.Value);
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
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void AnAsyncLambdasTaskIsJudgedWhetherOrNotAWrittenTargetGaveItsResult(bool targeted, bool inferred, bool refused)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(37), [], null, HandBuiltModel.Block(), isStatic: false, new FunctionType([], Task("Task<>", engine)))
        {
            IsAsync = true,
            IsTargetTyped = targeted,
            ResultInferred = inferred,
        };
        f.Root = Statement(lambda);

        Assert.Equal(refused ? ["MIST0600"] : [], RunWithAsyncResults().Select(finding => finding.Number.Value));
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

    [Fact]
    public void AnExtensionBlockClosedByItsReceiverIsAnInstantiation()
    {
        var block = new ExtensionBlock("payload", "Refusal", new Scope(null), null);
        var payload = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(payload);
        var closing = TypeSubstitution.ForParameters([payload], [engine]);
        var method = new Method("Wrap", engine, [], DeclarationFragments.Public) { ClosedBlock = block, BlockClosing = closing, DeclaringBlock = block };
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(30), new LocalVariable("e", engine));
        f.Root = Statement(new InvocationExpression(HandBuiltModel.Node(37), receiver, [], engine, method, []));

        var finding = Assert.Single(Run());
        Assert.Equal("MIST0536", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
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
    public void ALinearArgumentForAnUnconstrainedFieldIsRefusedAsAnInstantiationAndAsContainment()
    {
        var box = f.Class("Box");
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        box.FieldsList.Add(new Field("Item", item, default, default) { DeclaringType = box, DeclarationNode = HandBuiltModel.Node() });
        var resource = f.Class("Resource");
        resource.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Linear };
        f.Built.Model.ConstructorConstraintClosures.RecordType(box, [resource], HandBuiltModel.Node(37));

        Assert.Equal(["MIST0240", "MIST0536"], f.Run(new DisciplineAnalyzer()).Concat(Run()).Select(finding => finding.Number.Value));
    }

    private void AssertOnly(string? expected)
    {
        Assert.Equal(expected is null ? [] : [expected], Run().Select(finding => finding.Number.Value));
    }

    private IReadOnlyList<Diagnostic> Run()
    {
        return f.Run(new OwnedTypeArgumentAnalyzer());
    }

    private IReadOnlyList<Diagnostic> RunWithAsyncResults()
    {
        return [.. Run(), .. f.Run(new AsyncResultAnalyzer())];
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