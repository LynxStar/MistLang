using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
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
public sealed class FlagChangeAnalysisTests
{
    private readonly FlagsFragments f = new();
    private readonly ClassType holder = HandBuiltModel.Class("Holder");

    private IMistType Boolean => f.Built.Type("Boolean");

    [Theory]
    [InlineData("local", null)]
    [InlineData("field", null)]
    [InlineData("element", null)]
    [InlineData("writable ref", null)]
    [InlineData("property with a setter", null)]
    [InlineData("indexer with a setter", null)]
    [InlineData("property without a setter", "MIST0215")]
    [InlineData("readonly local", "MIST0207")]
    [InlineData("readonly parameter", "MIST0207")]
    [InlineData("readonly ref", "MIST0207")]
    [InlineData("readonly field", "MIST0262")]
    [InlineData("field of a readonly parameter", "MIST0252")]
    [InlineData("member of the enum", "MIST0210")]
    [InlineData("call result", "MIST0210")]
    public void ATargetIsJudgedAsForTheAssignmentOfTheWholeValue(string target, string? refusal)
    {
        var whole = Findings(new AssignmentExpression(HandBuiltModel.Node(), Target(target),
            new FlagsLiteralExpression(HandBuiltModel.Node(), [Target(target), Member("Read", 1L)], f.Access), f.Access));
        var flag = Findings(Change(Target(target)));

        Assert.Equal(refusal is null ? [] : [refusal], whole);
        Assert.Equal(whole, flag);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFieldWriteCountsAsOneForReadonlyAndPureMethods(bool pure)
    {
        IProgramAnalyzer analyzer = pure ? new PurityAnalyzer() : new ReadonlyAnalyzer();
        var write = judged(Change(Field(new ThisExpression(HandBuiltModel.Node(), holder))));
        var read = judged(new FlagReadExpression(HandBuiltModel.Node(), Field(new ThisExpression(HandBuiltModel.Node(), holder), isReadonly: true),
            Member("Read", 1L), f.Access, Boolean));

        _ = Assert.Single(write);
        Assert.Empty(read);

        IReadOnlyList<Diagnostic> judged(Expression expression)
        {
            var method = new Method("Peek", f.Integer, [], new MemberModifiers { IsReadonly = !pure, IsPure = pure })
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(expression)),
                DeclaringType = holder,
            };
            return f.Built.Analyze(analyzer, method.Body, owner: holder, member: method);
        }
    }

    [Fact]
    public void AnUnassignedVariableIsReadByTheChange()
    {
        var value = new LocalVariable("value", f.Access);

        var finding = Assert.Single(f.Built.Analyze(new DefiniteAssignmentAnalyzer(), HandBuiltModel.Block(
            new LocalDeclarationStatement(value, null), new ExpressionStatement(Change(new LocalReferenceExpression(HandBuiltModel.Node(37), value))))));

        Assert.Equal("MIST0220", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void NothingStaysKnownAboutTheVariable()
    {
        var value = new LocalVariable("value", f.Access);
        var result = new LocalVariable("result", Boolean);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(value, HandBuiltModel.Literal(f.Access, 1L)),
            new LocalDeclarationStatement(result, Change(new LocalReferenceExpression(HandBuiltModel.Node(), value))));
        var solution = FlowSolution<FactState>.Solve(FlowGraphBuilder.Build(body), new FactFlow(BodyHolders.Of(body), new LiftedReturns()), FactFlow.Nothing);
        var known = new List<Admitted>();
        solution.Replay((state, step) =>
        {
            if(state.TryGetValue(value, out var held))
            {
                known.Add(held.Values);
            }
        });

        Assert.Equal(Admitted.Exactly(1L), known[0]);
        Assert.Equal(Admitted.Between(int.MinValue, int.MaxValue), known[^1]);
    }

    [Theory]
    [InlineData("member", "'Access.None' has no flag to test. Write 'found == []' to ask whether nothing is on.")]
    [InlineData("literal", "'[]' has no flag to test. Write 'found == []' to ask whether nothing is on.")]
    public void AnIndexThatNamesNoFlagIsRefusedAsForARead(string index, string message)
    {
        Expression flags = index == "member" ? Member("None", 0L, 37) : new FlagsLiteralExpression(HandBuiltModel.Node(37), [], f.Access);

        var finding = Assert.Single(f.Built.Analyze(new FlagReadAnalyzer(), Change(Target("local"), flags)));

        Assert.Equal("MIST0701", finding.Number.Value);
        Assert.Equal(message, finding.Message);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Theory]
    [InlineData("read", "on", null)]
    [InlineData("shared", "on", "MIST0158")]
    [InlineData("maybe", "on", "MIST0157")]
    [InlineData("read", "number", "MIST0157")]
    public void TheIndexIsOfTheTargetsEnumAndTheValueIsABool(string index, string value, string? refusal)
    {
        _ = f.Fragments.Local("on", Boolean);
        var write = f.Bind(FlagsFragments.Assign(
            FlagsFragments.Local("read", FlagsFragments.Index(FlagsFragments.Local(index))), "=", FlagsFragments.Local(value)));

        var findings = f.Built.Analyze(new AssignabilityAnalyzer(), write);

        Assert.Equal(refusal is null ? [] : [refusal], findings.Select(finding => finding.Number.Value));
    }

    [Fact]
    public void AFindingSpellsTheWriteAsItWasWritten()
    {
        Assert.Equal("found[Access.Read] = true", RefinementFindings.Display(Change(Target("local"))));
    }

    private IReadOnlyList<string> Findings(Expression write)
    {
        var body = HandBuiltModel.Block(new ExpressionStatement(write));
        var user = HandBuiltModel.Class("User");
        var method = new Method("Run", f.Integer, [], new MemberModifiers { IsStatic = true }) { Body = body, DeclaringType = user };

        return [.. new IProgramAnalyzer[] { new PositionAnalyzer(), new AccessorAnalyzer(), new ReadonlyAnalyzer(), new AssignabilityAnalyzer() }
            .SelectMany(analyzer => f.Built.Analyze(analyzer, body, owner: user, member: method)).Select(finding => finding.Number.Value)];
    }

    private CompoundAssignmentExpression Change(Expression target, Expression? flags = null)
    {
        var change = new FlagChangeExpression(HandBuiltModel.Node(), flags ?? Member("Read", 1L), HandBuiltModel.Literal(Boolean, true), f.Access, Boolean);
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.SetFlags, change, Boolean, null, IncrementForm.None) { ResultType = f.Access };
    }

    private Expression Target(string target)
    {
        var node = HandBuiltModel.Node();
        var held = new LocalReferenceExpression(node, new LocalVariable("holder", holder));
        return target switch
        {
            "local" => Value(new LocalVariable("found", f.Access)),
            "field" => Field(held),
            "element" => new IndexExpression(node, new LocalReferenceExpression(node, new LocalVariable("items", f.Array(f.Access))), HandBuiltModel.Literal(f.Integer, 0L), f.Access),
            "writable ref" => Value(new LocalVariable("found", f.Access) { IsRef = true }),
            "property with a setter" => Property(held, new PropertyAccessor()),
            "indexer with a setter" => new IndexExpression(node, held, HandBuiltModel.Literal(f.Integer, 0L), f.Access)
            {
                Indexer = new Indexer(f.Access, [new Parameter("at", f.Integer)], DeclarationFragments.Public)
                {
                    DeclaringType = holder,
                    Getter = new PropertyAccessor(),
                    Setter = new PropertyAccessor(),
                },
            },
            "property without a setter" => Property(held, null),
            "readonly local" => Value(new LocalVariable("found", f.Access) { IsReadonly = true }),
            "readonly parameter" => Value(Parameter("found", f.Access)),
            "readonly ref" => Value(new LocalVariable("found", f.Access) { IsRef = true, IsReadonly = true }),
            "readonly field" => Field(held, isReadonly: true),
            "field of a readonly parameter" => Field(Value(Parameter("holder", holder))),
            "member of the enum" => Member("Read", 1L),
            _ => new InvocationExpression(node, new MethodReferenceExpression(node, Load()), [], f.Access, Load(), []),
        };
    }

    private Method Load()
    {
        return new Method("Load", f.Access, [], new MemberModifiers { IsStatic = true });
    }

    private static LocalVariable Parameter(string name, IMistType type)
    {
        var parameter = new Parameter(name, type, new ParameterModifier(true, false, OwnershipKind.Unrestricted, ByRefDirection.None));
        return new LocalVariable(name, type) { Parameter = parameter, IsReadonly = true };
    }

    private MemberAccessExpression Field(Expression receiver, bool isReadonly = false)
    {
        var field = new Field("Held", f.Access, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = isReadonly }) { DeclaringType = holder };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, f.Access, member: new FieldResult(field, holder, []));
    }

    private MemberAccessExpression Property(Expression receiver, PropertyAccessor? setter)
    {
        var property = new Property("Marks", f.Access, DeclarationFragments.Public) { DeclaringType = holder, Getter = new PropertyAccessor(), Setter = setter };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, f.Access, member: new PropertyResult(property, holder, []));
    }

    private MemberAccessExpression Member(string name, long value, int offset = 0)
    {
        var member = new EnumMember(name, false, HandBuiltModel.Literal(f.Integer, value));
        return new MemberAccessExpression(HandBuiltModel.Node(offset), new TypeReferenceExpression(HandBuiltModel.Node(), f.Access), name, f.Access, member: new EnumMemberResult(member, f.Access));
    }

    private static LocalReferenceExpression Value(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}