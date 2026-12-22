using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class HostedChainArgumentTests
{
    private const string Factory = "System.Func<T> __construct_T_0";
    private static readonly ParameterModifier Frozen = new(IsReadonly: false, IsRef: false, OwnershipKind.Frozen);

    private readonly LifetimeFragments f = new();
    private readonly ClassType derived = HandBuiltModel.Class("Derived", HandBuiltModel.Class("Parent"));
    private readonly TypeParameter made;
    private readonly Parameter kept;
    private readonly Parameter count;

    public HostedChainArgumentTests()
    {
        made = new TypeParameter("T", 0, derived.Scope, derived);
        made.ConstraintsList.Add(new ConstructorConstraint([]));
        kept = LifetimeFragments.Owned("a", f.Token);
        count = new Parameter("k", f.Int32);
    }

    [Fact]
    public void AClauseThatClonesInPlaceTellsTheBodyWhetherItHandedAParameterOn()
    {
        var (copied, clone) = CloneInPlace();

        var emitted = Emit([copied, kept],
            clone,
            (new Parameter("n", f.Int32), f.Call(f.Risky)),
            (LifetimeFragments.Owned("t", f.Token), f.Selected("switch", LifetimeFragments.Ref(kept), f.New(2))));

        Assert.Contains("p.Clone() : default!), ", emitted, StringComparison.Ordinal);
        AssertTold(emitted, @"__ChainArgument\d+\((?:flag, )?a, (?:flag, )?out var (?<told>__e\d+)\)");
        Assert.Matches(@"return Sink\.Risky\(\);\s*\}\s*catch\s*\{\s*a\.Drop\(\);\s*throw;", emitted);
    }

    [Fact]
    public void AClauseThatClonesInPlaceEndsAValueItLendsAsTheBodyBeginsAndWhereALaterArgumentThrows()
    {
        var (copied, clone) = CloneInPlace();

        var emitted = Emit([copied], clone, (new Parameter("t", f.Token, Frozen), f.New(1)), (new Parameter("n", f.Int32), f.Call(f.Risky)));

        var held = Assert.Single(Regex.Matches(emitted, @"MistOwnership\.Present\(new Token\(1\), out var (?<held>__e\d+)\).*__ChainArgument\d+\(\k<held>\).*\n\s*\{\s*\k<held>\.Drop\(\);"));
        Assert.Matches(@"return Sink\.Risky\(\);\s*\}\s*catch\s*\{\s*" + held.Groups["held"].Value + @"\.Drop\(\);\s*throw;", emitted);
    }

    [Fact]
    public void AnArgumentThatReadsAHiddenFactoryTellsTheBodyWhetherItHandedAParameterOn()
    {
        var make = new Method("Make", f.Token, [new Parameter("v", made)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        var emitted = EmitGeneric([kept], (LifetimeFragments.Owned("t", f.Token),
            f.Selected("switch", LifetimeFragments.Ref(kept), f.Call(make, Made()))));

        AssertTold(emitted, @"__ChainArgument\d+\(__construct_T_0, a, out var (?<told>__e\d+)\)");
        Assert.Matches($@"static Token __ChainArgument\d+\({Regex.Escape(Factory)}, Token a, out bool __e\d+\)", emitted);
    }

    [Theory]
    [InlineData("switch", true)]
    [InlineData("coalesce", true)]
    [InlineData("switch", false)]
    [InlineData("coalesce", false)]
    [InlineData("whole", true)]
    public void AnArgumentAfterACapturedValueIsPassedTheHiddenFactoryItReads(string selection, bool taken)
    {
        var target = taken ? LifetimeFragments.Owned("t", f.Token) : new Parameter("t", f.Token, Frozen);

        var emitted = EmitGeneric([], (target, selection == "whole" ? f.New(1) : f.Selected(selection, f.New(1), f.New(2))), (new Parameter("v", made), Made()));

        var clause = Assert.Single(Regex.Matches(emitted, @"out var (?<held>__e\d+)\), (?<host>__ChainArgument\d+)\(__construct_T_0, \k<held>\)\)"));
        Assert.Matches($@"static T {clause.Groups["host"].Value}\({Regex.Escape(Factory)}, Token (?<held>__e\d+)\)\s*\{{\s*try\s*\{{\s*return __construct_T_0\(\);\s*\}}\s*"
            + @"catch\s*\{\s*\k<held>\.Drop\(\);\s*throw;", emitted);
    }

    [Fact]
    public void AParameterForwardedThroughItsOnlyArmEndsOnceWhereALaterArgumentThrows()
    {
        var bound = f.Local("e");
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, bound), null, LifetimeFragments.Ref(bound));

        var emitted = Emit([kept],
            (LifetimeFragments.Owned("t", f.Token), new SwitchExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(kept), [arm], f.Token)),
            (new Parameter("n", f.Int32), f.Call(f.Risky)));

        Assert.Matches(@"return Sink\.Risky\(\);\s*\}\s*catch\s*\{\s*a\.Drop\(\);\s*throw;", emitted);
        Assert.DoesNotContain("out var", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AParameterAnArgumentWritesIsPassedByReferenceForTheArgumentsAfterIt()
    {
        var bump = new Method("Bump", f.Int32, [new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };

        var emitted = Emit([kept, count],
            (LifetimeFragments.Owned("t", f.Token), LifetimeFragments.Ref(kept)),
            (new Parameter("n", f.Int32), f.Call(bump, LifetimeFragments.Ref(count))),
            (new Parameter("m", f.Int32), LifetimeFragments.Ref(count)));

        var host = Assert.Single(Regex.Matches(emitted, @" : base\(a, (?<host>__ChainArgument\d+)\(a, ref k\), k\)")).Groups["host"].Value;
        Assert.Contains($"static int {host}(Token a, ref int k)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArgumentWhoseClosureWritesAParameterStaysInTheClauseAndStillTellsTheBody(bool writes)
    {
        var count = LifetimeFragments.Ref(this.count);
        Expression result = writes ? new AssignmentExpression(HandBuiltModel.Node(), count, HandBuiltModel.Literal(f.Int32, 9), f.Int32) : count;
        var function = new FunctionType([], f.Int32);
        var make = new Method("Make", f.Token, [new Parameter("f", function)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var closure = new LambdaExpression(HandBuiltModel.Node(), [], result, null, isStatic: false, function);

        var emitted = Emit([kept, this.count], (LifetimeFragments.Owned("t", f.Token),
            f.Selected("switch", LifetimeFragments.Ref(kept), f.Call(make, closure))));

        Assert.Equal(!writes, emitted.Contains("__ChainArgument", StringComparison.Ordinal));
        AssertTold(emitted, writes ? @"\(MistOwnership\.Present\(true, out var (?<told>__e\d+)\) is var _ \? .* : default!\)"
            : @"__ChainArgument\d+\((?:\w+, )+out var (?<told>__e\d+)\)");
    }

    [Fact]
    public void AByReferenceLikeParameterHandedOnAlongOnePathIsToldToTheBody()
    {
        var lease = LifetimeFragments.Owned("a", f.Lease);
        var other = LifetimeFragments.Owned("b", f.Lease);

        var emitted = Emit([lease, other], (LifetimeFragments.Owned("t", f.Lease),
            f.Selected("switch", LifetimeFragments.Ref(lease), LifetimeFragments.Ref(other))));

        AssertTold(emitted, @"__ChainArgument\d+\(a, b, (?:flag, )?out var (?<told>__e\d+), out var __e\d+\)");
    }

    private static void AssertTold(string emitted, string clause)
    {
        var told = Assert.Single(Regex.Matches(emitted, clause)).Groups["told"].Value;
        Assert.Contains($"MistOwnership.Handed(a, ref {told})", emitted, StringComparison.Ordinal);
        var held = Assert.Single(Regex.Matches(emitted, $@"var (?<held>__e\d+) = {told};")).Groups["held"].Value;
        Assert.Matches($@"finally\s*\{{\s*if \({held}\)\s*\{{\s*a\.Drop\(\);", emitted);
    }

    private static (Parameter Copied, (Parameter Parameter, Expression Argument) Clone) CloneInPlace()
    {
        var box = HandBuiltModel.Class("Box");
        box.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Affine };
        var copied = new Parameter("p", box, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed));
        return (copied, (LifetimeFragments.Owned("b", box), new CloneExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(copied))));
    }

    private NewExpression Made()
    {
        return new NewExpression(HandBuiltModel.Node(), made, [], null, [], null);
    }

    private string EmitGeneric(List<Parameter> own, params (Parameter Parameter, Expression Argument)[] passed)
    {
        derived.TypeParametersList.Add(made);
        using var witnesses = ClosingWitnesses.Enter([], [made]);
        return Emit(own, passed);
    }

    private string Emit(List<Parameter> own, params (Parameter Parameter, Expression Argument)[] passed)
    {
        var parent = (ClassType)derived.BaseType!;
        var source = new Constructor("Derived", derived, own, new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = new Constructor("Parent", parent, [.. passed.Select(pair => pair.Parameter)], new MemberModifiers()) { DeclaringType = parent },
            ChainParameterTypes = [.. passed.Select(pair => pair.Parameter.Type)],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.AddRange(passed.Select(pair => pair.Argument));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(source, derived, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}