using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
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
public sealed class ContextCallsSiteDecisionTests
{
    private const int Site = 37;
    private const int Outer = 53;

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Static = Public with { IsStatic = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType text;
    private readonly ClassType probe = HandBuiltModel.Class("Probe");
    private readonly List<SourceRoot> bodies = [];
    private readonly List<MistType> types = [];
    private readonly Method read;

    public ContextCallsSiteDecisionTests()
    {
        text = model.Type("String");
        types.Add(probe);
        read = Declare(probe, "Read", Static, HandBuiltModel.Block(), text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOperatorAloneCanRequireAContextKey(bool held)
    {
        var plus = new Operator(OperatorKind.Plus, probe, [new Parameter("a", probe), new Parameter("b", probe)], Static)
        {
            DeclaringType = probe,
        };
        plus.ContextBindingsList.Add(new ContextBinding(text, "key"));
        probe.OperatorsList.Add(plus);
        var sum = new BinaryExpression(HandBuiltModel.Node(Site), HandBuiltModel.Literal(probe), BinaryOperatorKind.Add, HandBuiltModel.Literal(probe), probe)
        {
            Operator = plus,
        };

        Entry(held ? Under(text, Run(sum)) : Run(sum));

        AssertRefused(Judge(), refused: !held, reachedAt: Site);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADropOwedAKeyAtTheExitOfALocalInAnAsyncBlockIsJudgedWhereTheBlockIsWritten(bool held)
    {
        var token = HandBuiltModel.Class("Token");
        token.Modifiers = Public with { Discipline = SubstructuralDiscipline.Linear };
        types.Add(token);
        _ = Declare(token, "Drop", Public, HandBuiltModel.Block(), text);
        var local = new LocalDeclarationStatement(new LocalVariable("held", token), HandBuiltModel.Literal(token, value: null, Site));
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(local), model.Type("Task"), isValueTask: false);
        Statement run = Run(block);

        Entry(held ? Under(text, run) : run);

        AssertRefused(Judge(), refused: !held, reachedAt: Site);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACompoundAssignmentRecordsTheCallOfItsDeclaredOperator(bool held)
    {
        var vec = HandBuiltModel.Struct("Vec");
        types.Add(vec);
        var body = HandBuiltModel.Block(Run(Call(read, Site)));
        var plus = new Operator(OperatorKind.Plus, vec, [new Parameter("a", vec), new Parameter("b", vec)], Static) { DeclaringType = vec, Body = body };
        vec.OperatorsList.Add(plus);
        bodies.Add(new SourceRoot(body, vec, MistAssembly.Synthetic, plus));
        var target = new LocalVariable("sum", vec);
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(Outer), new LocalReferenceExpression(HandBuiltModel.Node(), target), BinaryOperatorKind.Add,
            HandBuiltModel.Literal(vec), vec, plus, IncrementForm.None);
        Statement run = Run(compound);

        Entry(new LocalDeclarationStatement(target, HandBuiltModel.Literal(vec)), held ? Under(text, run) : run);

        AssertRefused(Judge(), refused: !held, reachedAt: Outer);
    }

    [Theory]
    [InlineData("getter", true)]
    [InlineData("setter", true)]
    [InlineData("neither", false)]
    public void ACompoundAssignmentReadsAndWritesAPropertyTarget(string owing, bool refused)
    {
        var holder = HandBuiltModel.Class("Holder");
        types.Add(holder);
        var shown = Accessor(holder, "Shown", getterOwes: owing == "getter", setterOwes: owing == "setter");
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), Read(shown, holder, Outer), BinaryOperatorKind.Add, HandBuiltModel.Literal(text), text, @operator: null, IncrementForm.None);

        Entry(Run(compound));

        AssertRefused(Judge(), refused, reachedAt: Outer);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public void AnAssignmentThroughARefPropertyCallsItsGetter(bool isRef, bool compounded, bool refused)
    {
        var holder = HandBuiltModel.Class("Holder");
        types.Add(holder);
        var shown = Accessor(holder, "Shown", getterOwes: true, setterOwes: false, Public with { IsRef = isRef });
        Expression written = compounded
            ? new CompoundAssignmentExpression(
                HandBuiltModel.Node(), Read(shown, holder, Outer), BinaryOperatorKind.Add, HandBuiltModel.Literal(text), text, @operator: null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), Read(shown, holder, Outer), HandBuiltModel.Literal(text), text);

        Entry(Run(written));

        AssertRefused(Judge(), refused, reachedAt: Outer);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnInitializerEntryWhoseTargetFailedRecordsNoSetterCall(bool failed, bool refused)
    {
        var holder = HandBuiltModel.Class("Holder");
        types.Add(holder);
        var shown = Accessor(holder, "Shown", getterOwes: false, setterOwes: true);
        var entry = new ObjectInitializerAssignment(
            HandBuiltModel.Node(Outer), "Shown", HandBuiltModel.Literal(text), text, member: new PropertyResult(shown, holder, []))
        {
            IsTargetFailed = failed,
        };

        Entry(Run(new NewExpression(HandBuiltModel.Node(), holder, [], constructor: null, [entry], parameterTypes: null)));

        AssertRefused(Judge(), refused, reachedAt: Outer);
    }

    [Theory]
    [InlineData("assigned", "getter", false)]
    [InlineData("assigned", "setter", true)]
    [InlineData("coalesced", "getter", true)]
    [InlineData("coalesced", "setter", true)]
    [InlineData("compounded", "getter", true)]
    [InlineData("compounded", "setter", true)]
    public void AnExtensionPropertyIsReachedInTheDirectionItsAssignmentUsesIt(string assignment, string owing, bool refused)
    {
        var tagged = Accessor(owner: null, "Tagged", getterOwes: owing == "getter", setterOwes: owing == "setter");
        var access = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(Outer), HandBuiltModel.Literal(text), tagged, "Carrier", text);
        Expression written = assignment == "compounded"
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), access, BinaryOperatorKind.Add, HandBuiltModel.Literal(text), text, @operator: null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), access, HandBuiltModel.Literal(text), text, assignment == "coalesced");

        Entry(Run(written));

        AssertRefused(Judge(), refused, reachedAt: Outer);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AnIndexFromTheEndRecordsTheReadOfItsCount(bool fromEnd, bool refused)
    {
        var holder = HandBuiltModel.Class("Holder");
        types.Add(holder);
        var integer = model.Type("Int32");
        var indexer = new Indexer(text, [new Parameter("index", integer)], Public) { DeclaringType = holder, Getter = new PropertyAccessor { Body = Owing(false) } };
        holder.IndexersList.Add(indexer);
        bodies.Add(new SourceRoot(indexer.Getter.Body!, holder, MistAssembly.Synthetic, indexer));
        var count = Accessor(holder, "Count", getterOwes: true, setterOwes: false);
        var element = new IndexExpression(HandBuiltModel.Node(Outer), HandBuiltModel.Literal(holder), HandBuiltModel.Literal(integer), text)
        {
            Indexer = indexer,
            FromEnd = fromEnd ? new CountedIndexer(indexer, integer, count) : null,
        };

        Entry(Run(element));

        AssertRefused(Judge(), refused, reachedAt: Outer);
    }

    private static void AssertRefused(IReadOnlyList<Diagnostic> diagnostics, bool refused, int reachedAt)
    {
        if(!refused)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("MIST0129", diagnostic.Number.Value);
        Assert.Equal(Site + 1, diagnostic.Position().Start.Column);
        var reached = Assert.Single(diagnostic.Related);
        Assert.Equal(RelatedRole.Instantiation, reached.Role);
        Assert.Equal(reachedAt + 1, reached.Location.Lines!.Value.Start.Column);
    }

    private IReadOnlyList<Diagnostic> Judge()
    {
        return model.Analyze(new ContextAnalyzer(), bodies, types);
    }

    private void Entry(params Statement[] statements)
    {
        _ = Declare(probe, "Main", Static, HandBuiltModel.Block(statements));
    }

    private Method Declare(MemberType owner, string name, MemberModifiers modifiers, Block body, params IMistType[] clauses)
    {
        var method = new Method(name, text, [], modifiers) { DeclaringType = owner, Body = body, DeclarationNode = HandBuiltModel.Node(Site) };

        foreach(var clause in clauses)
        {
            method.ContextBindingsList.Add(new ContextBinding(clause, "c") { Node = HandBuiltModel.Node(Site) });
        }

        owner.MethodsList.Add(method);
        bodies.Add(new SourceRoot(body, owner, MistAssembly.Synthetic, method));

        return method;
    }

    private Property Accessor(MemberType? owner, string name, bool getterOwes, bool setterOwes, MemberModifiers? modifiers = null)
    {
        var getter = new PropertyAccessor { Body = Owing(getterOwes) };
        var setter = new PropertyAccessor { Body = Owing(setterOwes) };
        var property = new Property(name, text, modifiers ?? Public) { DeclaringType = owner, Getter = getter, Setter = setter };
        owner?.PropertiesList.Add(property);
        bodies.Add(new SourceRoot(getter.Body!, owner, MistAssembly.Synthetic, property));
        bodies.Add(new SourceRoot(setter.Body!, owner, MistAssembly.Synthetic, property));

        return property;
    }

    private Block Owing(bool owes)
    {
        return owes ? HandBuiltModel.Block(Run(Call(read, Site))) : HandBuiltModel.Block();
    }

    private static MemberAccessExpression Read(Property property, MemberType declaring, int offset)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(offset), HandBuiltModel.Literal(declaring), property.Name, property.Type, member: new PropertyResult(property, declaring, []));
    }

    private static InvocationExpression Call(Method callee, int offset)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(), callee), [], callee.ReturnType, callee, []);
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    private static WithBlockStatement Under(IMistType key, params Statement[] body)
    {
        return new WithBlockStatement(HandBuiltModel.Literal(key), HandBuiltModel.Block(body), binding: null, keyType: key);
    }
}