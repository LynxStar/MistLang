using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ChainParameterLifetimeTests
{
    private static readonly ParameterModifier Frozen = new(IsReadonly: false, IsRef: false, OwnershipKind.Frozen);
    private static readonly ParameterModifier Location = new(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref);

    private readonly LifetimeFragments f = new();
    private readonly Parameter first;
    private readonly Parameter second;

    public ChainParameterLifetimeTests()
    {
        first = LifetimeFragments.Owned("a", f.Token);
        second = LifetimeFragments.Owned("b", f.Token);
    }

    [Theory]
    [InlineData("forwarded", "None", "AtExit")]
    [InlineData("eaten inside an argument", "None", "AtExit")]
    [InlineData("lent", "AtExit", "AtExit")]
    [InlineData("one of two forwarded", "Guarded", "Guarded")]
    [InlineData("forwarded and assigned again", "Guarded", "AtExit")]
    public void ABodyOwesOnlyWhatItsChainClauseHasNotHandedOn(string shape, string passed, string kept)
    {
        var source = Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), shape);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), source.Body!, source);

        Assert.Equal((passed, kept), (plan.ReleaseOf(first).ToString(), plan.ReleaseOf(second).ToString()));
    }

    [Theory]
    [InlineData("forwarded", "b")]
    [InlineData("forwarded before an argument that may throw", "a b")]
    public void AnExitDropNamesWhatAThrowingArgumentLeavesToTheClause(string shape, string dropped)
    {
        var source = Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), shape);

        var exits = PurityJudge.ExitDrops(new FlowGraphs(), source.Body!, source).Select(exit => exit.Name);

        Assert.Equal(dropped, string.Join(' ', exits));
    }

    [Theory]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("struct", false)]
    [InlineData("struct", true)]
    public void ARelevantParameterEndsInTheBodyEvenWhereTheClauseHandsItOn(string kind, bool taken)
    {
        var parameter = LifetimeFragments.Owned("r", f.Shared, OwnershipKind.Unrestricted);
        var target = new Parameter("t", f.Shared, taken ? default : Frozen);
        var (source, emitted) = Relevant(kind, parameter, [target], [LifetimeFragments.Ref(parameter)]);

        Assert.Matches(@"finally\s*\{\s*r\.Drop\(\);", emitted);
        Assert.Equal("r", Assert.Single(PurityJudge.ExitDrops(new FlowGraphs(), source.Body!, source)).Name);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    public void ARelevantParameterHandedOnBeforeAnArgumentThatThrowsStillEnds(string kind)
    {
        var parameter = LifetimeFragments.Owned("r", f.Shared, OwnershipKind.Unrestricted);
        var (_, emitted) = Relevant(
            kind, parameter, [new Parameter("t", f.Shared), new Parameter("n", f.Int32)], [LifetimeFragments.Ref(parameter), f.Call(f.Risky)]);

        Assert.Matches(@"Sink\.Risky\(\)[^{}]*\}\s*catch\s*\{\s*r\.Drop\(\);\s*throw;", emitted);
    }

    [Theory]
    [InlineData("class", "call")]
    [InlineData("class", "construction")]
    [InlineData("struct", "call")]
    [InlineData("struct", "construction")]
    public void ARelevantParameterAnArgumentPassesOnOnlyOnePathStillEndsInTheBody(string kind, string passing)
    {
        var parameter = LifetimeFragments.Owned("r", f.Shared, OwnershipKind.Unrestricted);
        var taken = new Parameter("t", f.Shared);
        Expression passed = passing == "call"
            ? f.Call(new Method("Use", f.Int32, [taken], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }, LifetimeFragments.Ref(parameter))
            : new NewExpression(HandBuiltModel.Node(), f.Box, [LifetimeFragments.Ref(parameter)], new Constructor("Box", f.Box, [taken], default) { DeclaringType = f.Box }, [], [f.Shared]);
        Expression kept = passing == "call" ? HandBuiltModel.Literal(f.Int32, 7) : LifetimeFragments.Fresh(f.Box);
        var (source, emitted) = Relevant(kind, parameter, [new Parameter("n", passed.Type)], [f.Selected("switch", kept, passed)]);

        Assert.Matches(@"finally\s*\{\s*r\.Drop\(\);", emitted);
        Assert.Equal("r", Assert.Single(PurityJudge.ExitDrops(new FlowGraphs(), source.Body!, source)).Name);
    }

    [Fact]
    public void AChainClauseEndsItsParametersWhereAnArgumentThrowsAndTheBodyEndsOnlyTheOneItKept()
    {
        var emitted = Native(Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), "forwarded before an argument that may throw"));

        var host = Assert.Single(Regex.Matches(emitted, @" : base\(a, (?<host>__ChainArgument\d+)\(a, b\)\)")).Groups["host"].Value;
        Assert.Matches($@"static int {host}\(Token a, Token b\)\s*\{{\s*try\s*\{{\s*return Sink\.Risky\(\);\s*\}}\s*catch\s*\{{\s*b\.Drop\(\);\s*a\.Drop\(\);\s*throw;", emitted);
        _ = Assert.Single(Regex.Matches(emitted, @"\ba\.Drop\(\);"));
        Assert.Equal(2, Regex.Matches(emitted, @"\bb\.Drop\(\);").Count);
    }

    [Fact]
    public void AChainClauseTellsTheBodyWhichParameterASelectionHandedOn()
    {
        var emitted = Native(Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), "one of two forwarded"));

        var clause = Assert.Single(Regex.Matches(emitted, @" : base\(__ChainArgument\d+\(a, b, (?:flag, )?out var (?<a>__e\d+), out var (?<b>__e\d+)\)\)"));
        foreach(var name in new[] { "a", "b" })
        {
            var flag = clause.Groups[name].Value;
            Assert.Contains($"MistOwnership.Handed({name}, ref {flag})", emitted, StringComparison.Ordinal);
            var held = Assert.Single(Regex.Matches(emitted, $@"var (?<held>__e\d+) = {flag};")).Groups["held"].Value;
            _ = Assert.Single(Regex.Matches(emitted, $@"finally\s*\{{\s*if \({held}\)\s*\{{\s*{name}\.Drop\(\);"));
        }
    }

    [Fact]
    public void AChainClauseTellsTheBodyWhatAByReferenceArgumentHandedOnOnOnePath()
    {
        var emitted = Native(Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), "eaten on one path inside a location"));

        var flag = Assert.Single(Regex.Matches(emitted, @" : base\(ref \(MistOwnership\.Present\(true, out var (?<flag>__e\d+)\) is var _ \? ref Sink\.At\([^:]*"
            + @"Sink\.Eat\(MistOwnership\.Handed\(a, ref \k<flag>\)\).* : ref MistOwnership\.NoMatchingLocation<\w+>\(\)\)\)")).Groups["flag"].Value;
        var held = Assert.Single(Regex.Matches(emitted, $@"var (?<held>__e\d+) = {flag};")).Groups["held"].Value;
        Assert.Matches($@"finally\s*\{{\s*if \({held}\)\s*\{{\s*a\.Drop\(\);", emitted);
    }

    [Fact]
    public void ABodyOwesAParameterWhoseDropIsInheritedOnlyWhereItsChainClauseKeptIt()
    {
        var type = f.Inheriting(isStruct: true);
        var parameter = LifetimeFragments.Owned("t", type);
        var eat = new Method("Eat", f.Int32, [LifetimeFragments.Owned("t", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(parameter), LifetimeFragments.Made(type), type);
        var source = Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), [parameter], [new Parameter("n", f.Int32)],
            [f.Selected("switch", f.Call(eat, LifetimeFragments.Ref(parameter)), HandBuiltModel.Literal(f.Int32, 3))], LifetimeFragments.Run(assignment));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), source.Body!, source);

        Assert.Equal(Holding.Owned | Holding.Unowned, plan.EntryOf(parameter));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(parameter));
        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(parameter, owner);
    }

    [Fact]
    public void AChainLoweredToACallEndsWhatItHoldsWhereTheCallNeverRan()
    {
        var parent = HandBuiltModel.Struct("Parent");
        var derived = HandBuiltModel.Struct("Derived");
        var source = Chaining(derived, parent, "forwarded before an argument that may throw");
        var emitted = Lowered(source, derived, parent);

        Assert.Matches(@"var (?<held>__e\d+) = true;\s*try\s*\{\s*__Parent_ctor\(a, MistOwnership\.Handed<int>\(Sink\.Risky\(\), ref \k<held>\)\);\s*\}\s*"
            + @"catch\s*\{\s*b\.Drop\(\);\s*if \(\k<held>\)\s*\{\s*a\.Drop\(\);\s*\}\s*throw;", emitted);
        _ = Assert.Single(Regex.Matches(emitted, @"\ba\.Drop\(\);"));
        Assert.Equal(2, Regex.Matches(emitted, @"\bb\.Drop\(\);").Count);
    }

    private static (Constructor Source, string Emitted) Relevant(string kind, Parameter own, Parameter[] parameters, Expression[] arguments)
    {
        MemberType derived = kind == "class" ? HandBuiltModel.Class("Derived") : HandBuiltModel.Struct("Derived");
        MemberType parent = kind == "class" ? HandBuiltModel.Class("Parent") : HandBuiltModel.Struct("Parent");
        var source = Chaining(derived, parent, [own], parameters, arguments);
        return (source, kind == "class" ? Native(source) : Lowered(source, (StructType)derived, (StructType)parent));
    }

    private static string Lowered(Constructor source, StructType derived, StructType parent)
    {
        derived.BaseType = parent;
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ConstructorEmitter.Emit(source, derived, writer, diagnostics, new Dictionary<StructType, string> { [parent] = "__Parent_ctor" });

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static string Native(Constructor source)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ConstructorEmitter.Emit(source, source.DeclaringType!, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private Constructor Chaining(MemberType derived, MemberType parent, string shape)
    {
        var taken = LifetimeFragments.Owned("t", f.Token);
        var number = new Parameter("n", f.Int32);
        var eat = new Method("Eat", f.Int32, [LifetimeFragments.Owned("t", f.Token)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var (parameters, arguments) = shape switch
        {
            "eaten inside an argument" => (new[] { number }, new Expression[] { f.Call(eat, LifetimeFragments.Ref(first)) }),
            "eaten on one path inside a location" => ([new Parameter("n", f.Int32, Location)],
                [f.Call(new Method("At", f.Int32, [number], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink },
                    f.Selected("switch", f.Call(eat, LifetimeFragments.Ref(first)), HandBuiltModel.Literal(f.Int32, 3)))]),
            "lent" => ([new Parameter("t", f.Token, Frozen)], [LifetimeFragments.Ref(first)]),
            "one of two forwarded" => ([taken], [f.Selected("switch", LifetimeFragments.Ref(first), LifetimeFragments.Ref(second))]),
            "forwarded before an argument that may throw" => ([taken, number], [LifetimeFragments.Ref(first), f.Call(f.Risky)]),
            _ => ([taken], [LifetimeFragments.Ref(first)]),
        };
        Statement[] body = shape == "forwarded and assigned again"
            ? [LifetimeFragments.Run(new AssignmentExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(first), f.New(2), f.Token))]
            : [];
        return Chaining(derived, parent, [first, second], parameters, arguments, body);
    }

    private static Constructor Chaining(
        MemberType derived, MemberType parent, List<Parameter> own, Parameter[] parameters, Expression[] arguments, params Statement[] body)
    {
        var source = new Constructor(derived.Name, derived, own, new MemberModifiers())
        {
            DeclaringType = derived,
            DeclarationNode = HandBuiltModel.Node(),
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = new Constructor(parent.Name, parent, [.. parameters], new MemberModifiers()) { DeclaringType = parent },
            ChainParameterTypes = [.. parameters.Select(parameter => parameter.Type)],
            Body = HandBuiltModel.Block(body),
        };
        source.ChainArgumentsList.AddRange(arguments);
        return source;
    }
}