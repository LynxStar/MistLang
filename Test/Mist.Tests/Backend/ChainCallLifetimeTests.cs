using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ChainCallLifetimeTests
{
    private const string Made = @"MistOwnership\.Taken\((?<held>__e\d+) = new Token\(1\), ref (?<flag>__e\d+)\)";

    private readonly LifetimeFragments f = new();
    private readonly ResultModel results = new();

    [Theory]
    [InlineData("lent inside an argument")]
    [InlineData("lent to the chained constructor")]
    [InlineData("taken before an argument that may throw")]
    public void AChainLoweredToACallEndsWhatItIsLentAndWhatALaterArgumentAbandons(string shape)
    {
        var parent = HandBuiltModel.Struct("Parent");
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = parent;
        var source = Chaining(derived, parent, ConstructorChainKind.Base, shape);

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        StructInitEmitter.EmitChainCall(source, derived, new Dictionary<StructType, string> { [parent] = "__Parent_ctor" }, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        var made = Assert.Single(Regex.Matches(emitted, Made));
        var (held, flag) = (made.Groups["held"].Value, made.Groups["flag"].Value);
        var call = emitted.IndexOf("__Parent_ctor(", StringComparison.Ordinal);
        var ends = emitted.IndexOf("finally", StringComparison.Ordinal);
        var release = Assert.Single(Regex.Matches(emitted, $@"if \({flag}\)\s*\{{\s*{held}\.Drop\(\);"));
        Assert.True(emitted.IndexOf("try", StringComparison.Ordinal) < call && call < made.Index && made.Index < ends && ends < release.Index, emitted);
        Assert.Equal(shape.StartsWith("taken", StringComparison.Ordinal),
            emitted.Contains($"MistOwnership.Handed<int>(Sink.Risky(), ref {flag})", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ConstructorChainKind.This)]
    [InlineData(ConstructorChainKind.Base)]
    public void AChainClauseCapturesWhatItLendsTheChainedConstructorAndEndsItAsTheBodyBegins(ConstructorChainKind kind)
    {
        var emitted = Native(kind, "lent to the chained constructor");

        var captured = Assert.Single(Regex.Matches(emitted,
            $@" : {kind.ToString().ToLowerInvariant()}\(MistOwnership\.Present\(new Token\(1\), out var (?<held>__e\d+)\)\)\s*\{{\s*(?<first>[^\n]*)"));
        Assert.Equal($"{captured.Groups["held"].Value}.Drop();", captured.Groups["first"].Value.Trim());
        Assert.DoesNotContain("catch", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AChainClauseCapturesAFreshPayloadWrappedInALentResultAndEndsItAsTheBodyBegins()
    {
        var emitted = Native(ConstructorChainKind.Base, "wrapped and lent");

        var captured = Assert.Single(Regex.Matches(emitted,
            @" : base\(MistOwnership\.Present\([^\n]*new Token\(1\)[^\n]*, out var (?<held>__e\d+)\)\)\s*\{\s*(?<first>[^\n]*)"));
        Assert.StartsWith(captured.Groups["held"].Value, captured.Groups["first"].Value.Trim(), StringComparison.Ordinal);
        _ = Assert.Single(Regex.Matches(emitted, @"\bDrop\(\);"));
    }

    [Fact]
    public void AChainClauseEndsATakenOperandWhereALaterArgumentThrows()
    {
        var emitted = Native(ConstructorChainKind.This, "taken before an argument that may throw");

        var clause = Assert.Single(Regex.Matches(emitted,
            @" : this\(MistOwnership\.Present\(new Token\(1\), out var (?<held>__e\d+)\), (?<host>__ChainArgument\d+)\((?<passed>__e\d+)\)\)"));
        var held = clause.Groups["held"].Value;
        Assert.Equal(held, clause.Groups["passed"].Value);
        Assert.Matches($@"private static int {clause.Groups["host"].Value}\(Token {held}\)\s*\{{\s*try\s*\{{\s*return Sink\.Risky\(\);\s*\}}\s*catch\s*\{{\s*{held}\.Drop\(\);\s*throw;",
            emitted);
        _ = Assert.Single(Regex.Matches(emitted, $@"{held}\.Drop\(\);"));
    }

    [Theory]
    [InlineData("lent inside an argument", @" : this\(__ChainArgument\d+\(\)\)")]
    [InlineData("taken with nothing after it", @" : this\(new Token\(1\)\)")]
    public void AChainClauseWhoseCallHoldsNothingOfItsOwnCapturesNothing(string shape, string clause)
    {
        var emitted = Native(ConstructorChainKind.This, shape);

        Assert.Matches(clause, emitted);
        Assert.DoesNotContain("MistOwnership.Present", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("catch", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChainArgumentThatMatchesATemporaryEndsItWithTheArmsBinding(bool lowered)
    {
        var emitted = lowered ? Lowered("matched inside an argument") : Native(ConstructorChainKind.Base, "matched inside an argument");

        Assert.Equal(!lowered, Regex.IsMatch(emitted, @" : base\(__ChainArgument\d+\(\)\)"));
        var made = Assert.Single(Regex.Matches(emitted, Made));
        var bound = emitted.IndexOf("case var e:", made.Index, StringComparison.Ordinal);
        var handed = emitted.IndexOf($"{made.Groups["flag"].Value} = false;", made.Index, StringComparison.Ordinal);
        var ended = Assert.Single(Regex.Matches(emitted, @"\be\.Drop\(\);"));
        Assert.True(made.Index < bound && bound < handed && handed < ended.Index, emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChainArgumentThatYieldsTheArmsBindingHandsItOnUndropped(bool lowered)
    {
        var emitted = lowered ? Lowered("matched and handed on") : Native(ConstructorChainKind.Base, "matched and handed on");

        _ = Assert.Single(Regex.Matches(emitted, Made));
        Assert.DoesNotMatch(@"\be\.Drop\(\);", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbsorbedConstructorReleasesTheParameterItOwnsOnce(bool reassigned)
    {
        var parent = HandBuiltModel.Struct("Parent");
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = parent;
        var owned = LifetimeFragments.Owned("t", f.Token);
        var constructor = new Constructor("Parent", parent, [owned], DeclarationFragments.Public)
        {
            DeclaringType = parent,
            Body = reassigned
                ? HandBuiltModel.Block(LifetimeFragments.Run(new AssignmentExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(owned), f.New(2), f.Token)))
                : HandBuiltModel.Block(),
        };
        parent.ConstructorsList.Add(constructor);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        TypeEmitter.Emit(derived, ConstraintClosureMap.Build(f.Model.Model, diagnostics), f.Model.Model.VariadicUses, writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        var body = emitted[emitted.IndexOf("void __Parent_ctor(Token t)", StringComparison.Ordinal)..];
        var release = Assert.Single(Regex.Matches(body, @"\bt\.Drop\(\);"));
        Assert.True(body.IndexOf("finally", StringComparison.Ordinal) is > 0 and var ends && ends < release.Index, body);
        Assert.Equal(reassigned, body.Contains("MistExchange.Assign<Token>(ref t, new Token(2)", StringComparison.Ordinal));
    }

    private string Lowered(string shape)
    {
        var parent = HandBuiltModel.Struct("Parent");
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = parent;
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        StructInitEmitter.EmitChainCall(Chaining(derived, parent, ConstructorChainKind.Base, shape), derived,
            new Dictionary<StructType, string> { [parent] = "__Parent_ctor" }, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private SwitchExpression Matched(bool yields)
    {
        var bound = f.Local("e");
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, bound), null,
            yields ? LifetimeFragments.Ref(bound) : HandBuiltModel.Literal(f.Int32, 2));
        return new SwitchExpression(HandBuiltModel.Node(), f.New(1), [arm], arm.Result.Type);
    }

    private string Native(ConstructorChainKind kind, string shape)
    {
        var parent = HandBuiltModel.Class("Parent");
        var derived = HandBuiltModel.Class("Derived", parent);
        var source = Chaining(derived, kind == ConstructorChainKind.Base ? parent : derived, kind, shape);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(source, derived, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private Constructor Chaining(MemberType declaring, MemberType target, ConstructorChainKind kind, string shape)
    {
        var frozen = new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen);
        var glance = new Method("Glance", f.Int32, [new Parameter("t", f.Token, frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var (parameters, arguments) = shape switch
        {
            "lent inside an argument" => (new[] { new Parameter("n", f.Int32) }, new Expression[] { f.Call(glance, f.New(1)) }),
            "lent to the chained constructor" => ([new Parameter("t", f.Token, frozen)], [f.New(1)]),
            "wrapped and lent" => ([new Parameter("r", results.Result(f.Token, results.Text), frozen)],
                [new ResultConstructionExpression(HandBuiltModel.Node(), f.New(1), results.Result(f.Token, results.Text), ResultCase.Success)]),
            "matched inside an argument" => ([new Parameter("n", f.Int32)], [Matched(yields: false)]),
            "matched and handed on" => ([LifetimeFragments.Owned("t", f.Token)], [Matched(yields: true)]),
            "taken with nothing after it" => ([LifetimeFragments.Owned("t", f.Token)], [f.New(1)]),
            _ => ([LifetimeFragments.Owned("t", f.Token), new Parameter("n", f.Int32)], [f.New(1), f.Call(f.Risky)]),
        };
        var chained = new Constructor(target.Name, target, [.. parameters], new MemberModifiers()) { DeclaringType = target };
        var source = new Constructor(declaring.Name, declaring, [], new MemberModifiers())
        {
            DeclaringType = declaring,
            ChainKind = kind,
            ChainedConstructor = chained,
            ChainParameterTypes = [.. parameters.Select(parameter => parameter.Type)],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.AddRange(arguments);
        return source;
    }
}