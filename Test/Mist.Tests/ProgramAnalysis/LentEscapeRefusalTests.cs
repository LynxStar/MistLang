using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LentEscapeRefusalTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData("owning local", "in 'kept'")]
    [InlineData("owning field", "in 'owner.Inner'")]
    [InlineData("owning parameter", "to parameter 'kept'")]
    [InlineData("owned return", "from this member")]
    [InlineData("constructor argument", "to parameter 'kept'")]
    [InlineData("object initializer", "in 'Inner'")]
    [InlineData("tuple element", "in a tuple")]
    [InlineData("inferred alias", "which readonly ref does not allow")]
    [InlineData("pattern alias", "in 'kept'")]
    public void ALeaseCannotMoveIntoOwningStorage(string form, string destination)
    {
        var box = f.F.Engine;
        var x = Parameter("x", box, Tier("borrowed"));
        var y = new LocalVariable("alias", box);
        var kept = new LocalVariable("kept", box) { Ownership = OwnershipKind.Owned };
        var value = Ref(x, 37);
        var owner = new LocalVariable("owner", f.Gauge);
        var field = Access(Ref(owner), f.Inner);
        var take = f.Static("Take", f.F.Int32, new Parameter("kept", box, Tier("owned")));
        var constructor = new Constructor(f.Gauge.Name, f.Gauge, [new Parameter("kept", box, Tier("owned"))], default) { DeclaringType = f.Gauge };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), f.Inner.Name, value, box, member: new FieldResult(f.Inner, f.Gauge, []));
        var tuple = new TupleType([box, f.F.Int32]);
        var madeTuple = new TupleLiteralExpression(HandBuiltModel.Node(), [value, HandBuiltModel.Literal(f.F.Int32, 1L)], [null, null], tuple);

        var body = form switch
        {
            "owning field" => HandBuiltModel.Block(Declare(owner, Fresh(f.Gauge)), Run(Store(field, value))),
            "owning parameter" => HandBuiltModel.Block(Run(Call(take, null, 0, value))),
            "owned return" => HandBuiltModel.Block(new ReturnStatement(value, box)),
            "constructor argument" => HandBuiltModel.Block(Run(Fresh(f.Gauge, constructor, 0, value))),
            "object initializer" => HandBuiltModel.Block(Run(UsesFragments.New(f.Gauge, null, [], entry))),
            "tuple element" => HandBuiltModel.Block(Declare(new LocalVariable("pair", tuple), madeTuple)),
            "inferred alias" => HandBuiltModel.Block(Declare(y, Ref(x)), Declare(kept, Ref(y, 37))),
            "pattern alias" => HandBuiltModel.Block(new IfStatement(
                new IsPatternExpression(HandBuiltModel.Node(), Ref(x), new TypeTestPattern(HandBuiltModel.Node(), box, y), f.F.Model.Type("Boolean")),
                HandBuiltModel.Block(Declare(kept, Ref(y, 37))), null)),
            _ => HandBuiltModel.Block(Declare(kept, value)),
        };

        var diagnostic = Assert.Single(Analyze(body, [x], form == "owned return" ? box : null));

        var expected = form == "inferred alias" ? ProgramAnalysisDiagnostics.NoTierFits : ProgramAnalysisDiagnostics.LentReferenceEscapes;
        Assert.Same(expected, diagnostic.Descriptor);

        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains(destination, diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("borrowed")]
    [InlineData("frozen")]
    public void ALeaseCannotFillAnOwnedConstructorChainParameter(string tier)
    {
        var box = f.F.Engine;
        var x = Parameter("x", box, Tier(tier));
        var target = new Constructor(f.Gauge.Name, f.Gauge, [new Parameter("kept", box, Tier("owned"))], default) { DeclaringType = f.Gauge };
        var body = HandBuiltModel.Block();
        var chain = new Constructor(f.Gauge.Name, f.Gauge, [x.Parameter!], default)
        {
            DeclaringType = f.Gauge,
            ChainedConstructor = target,
            ChainKind = ConstructorChainKind.This,
            Body = body,
        };
        chain.ChainArgumentsList.Add(Ref(x, 37));

        var diagnostic = Assert.Single(f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, f.Gauge], f.Gauge, chain));

        Assert.Equal(ProgramAnalysisDiagnostics.LentReferenceEscapes, diagnostic.Descriptor);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("to parameter 'kept'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosureCannotCaptureAnAliasOfALease(bool localFunction)
    {
        var box = f.F.Engine;
        var x = Parameter("x", box, Tier("borrowed"));
        var alias = new LocalVariable("alias", box);
        var read = Access(Ref(alias), f.F.Rpm);
        var function = f.F.Model.Interner.GetOrCreateFunctionType([], f.F.Int32);
        var node = HandBuiltModel.Node(37);
        var look = new Method("Look", f.F.Int32, [], default)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(read, f.F.Int32)),
            DeclarationNode = node,
        };
        Statement closure = localFunction
            ? new LocalFunctionStatement(look, [])
            : Run(new LambdaExpression(node, [], read, null, false, function));
        var body = HandBuiltModel.Block(Declare(alias, Ref(x)), closure);

        var diagnostic = Assert.Single(Analyze(body, [x]));

        Assert.Same(ProgramAnalysisDiagnostics.CapturedBinding, diagnostic.Descriptor);

        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("alias", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("borrowed")]
    [InlineData("frozen")]
    [InlineData("readonly ref")]
    public void ALeaseCanBeLentOnAtItsOwnTier(string tier)
    {
        var box = f.F.Engine;
        var x = Parameter("x", box, Tier(tier));
        var inner = Parameter("inner", box, Tier(tier));
        var read = Access(Ref(inner), f.F.Rpm);
        var inspect = Local("Inspect", f.F.Int32, HandBuiltModel.Block(new ReturnStatement(read, f.F.Int32)), inner);
        var body = HandBuiltModel.Block(inspect, Run(Call(inspect.Function, null, 0, Ref(x))));

        Assert.Empty(Analyze(body, [x]));
    }

    [Fact]
    public void CopyableDataCanBeStoredFromALease()
    {
        var x = Parameter("x", f.F.Engine, Tier("borrowed"));
        var source = Access(Ref(x), f.F.Rpm);
        var counter = new LocalVariable("counter", f.F.Int32);
        var body = HandBuiltModel.Block(Declare(counter, HandBuiltModel.Literal(f.F.Int32, 0L)), Run(Store(Ref(counter), source)));

        Assert.Empty(Analyze(body, [x]));
    }

    [Fact]
    public void AnOrdinaryValueReadThroughARefCanBeStored()
    {
        var ordinary = HandBuiltModel.Class("Ordinary");
        var x = Parameter("x", ordinary, Tier("ref"));
        var kept = Member(HandBuiltModel.Class("Storage"), "Kept", ordinary, isStatic: true);
        var body = HandBuiltModel.Block(Run(Store(Static(kept), Ref(x))));

        Assert.Empty(f.F.Model.Analyze(new EscapeAnalyzer(), body));
    }

    private IReadOnlyList<Diagnostic> Analyze(Block body, IReadOnlyList<LocalVariable> inputs, IMistType? returns = null)
    {
        var method = new Method("Keep", returns ?? f.F.Model.Type("Void"), [.. inputs.Select(input => input.Parameter!)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Gauge,
            Body = body,
            ReturnOwnership = returns is null ? OwnershipKind.Unrestricted : OwnershipKind.Owned,
        };
        return f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, f.Gauge], f.Gauge, method);
    }
}