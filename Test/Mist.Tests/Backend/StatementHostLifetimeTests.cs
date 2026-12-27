using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StatementHostLifetimeTests
{
    [Fact]
    public void HostedSwitchUsesThePlannedOwnerForBothArmsAndReleasesItBeforeReturning()
    {
        var f = new LifetimeFragments();
        var fieldType = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var field = OwnedSlotFragments.Hold(f.Token, "Contents", fieldType);
        var owner = f.Call(f.Make);
        var scrutinee = OwnedSlotFragments.Access(owner, field);
        var first = f.Local("first", fieldType, OwnershipKind.Borrowed);
        var later = f.Local("later", fieldType, OwnershipKind.Borrowed);
        var mutation = new Method("Mutate", f.Boolean, [], default) { DeclaringType = fieldType };
        var guard = UsesFragments.Call(mutation, Ref(first));
        var choice = Switch(scrutinee, f.Int32,
            Arm(Test(fieldType, first), HandBuiltModel.Literal(f.Int32, 0), guard),
            Arm(Test(fieldType, later), f.Count(later)));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.HoldSwitchFieldOwner(choice, owner);
        var method = new StatementHost.Hosted("Initialize", choice, f.Int32, [], null, plan);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        StatementHost.EmitMethods([method], writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        var make = Assert.Single(Regex.Matches(emitted, @"(?<owner>__e\d+) = Sink\.Make\(\);"));
        var holder = make.Groups["owner"].Value;
        var release = Assert.Single(Regex.Matches(emitted, $@"{holder}\.Drop\(\);"));
        var mutate = emitted.IndexOf($"{holder}.Contents.Mutate()", StringComparison.Ordinal);
        var read = emitted.IndexOf($"{holder}.Contents.Count", StringComparison.Ordinal);
        Assert.True(make.Index < mutate && mutate < read && read < release.Index, emitted);
        Assert.True(release.Index < emitted.IndexOf("return ", StringComparison.Ordinal), emitted);
    }

    [Theory]
    [InlineData("lent argument")]
    [InlineData("receiver")]
    public void AValueThatLendsAFreshTemporaryIsHostedAndEndsItAsItReturns(string use)
    {
        var f = new LifetimeFragments();
        var glance = new Method("Glance", f.Int32, [new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var count = new Field("Count", f.Int32, default, default) { DeclaringType = f.Token };
        Expression value = use == "receiver"
            ? new MemberAccessExpression(HandBuiltModel.Node(), f.New(1), "Count", f.Int32, member: new FieldResult(count, f.Token, []))
            : f.Call(glance, f.New(1));
        var site = new CSharpWriter();
        var methods = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        var hosted = StatementHost.Emit(value, "__InitializeF", f.Int32, [], site, diagnostics);
        StatementHost.EmitMethods(hosted is null ? [] : [hosted], methods, diagnostics);

        Assert.True(StatementHost.NeedsStatements(value));
        Assert.Equal("__InitializeF()", site.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = methods.ToString();
        var made = Assert.Single(Regex.Matches(emitted, @"MistOwnership\.Taken\((?<held>__e\d+) = new Token\(1\), ref (?<flag>__e\d+)\)"));
        var release = Assert.Single(Regex.Matches(emitted, $@"if \({made.Groups["flag"].Value}\)\s*\{{\s*{made.Groups["held"].Value}\.Drop\(\);"));
        var returned = emitted.IndexOf("return ", StringComparison.Ordinal);
        Assert.True(returned >= 0 && returned < made.Index && made.Index < emitted.IndexOf("finally", StringComparison.Ordinal)
            && emitted.IndexOf("finally", StringComparison.Ordinal) < release.Index, emitted);
    }

    [Theory]
    [InlineData("lent argument")]
    [InlineData("receiver")]
    public void AValueStandingAmongStatementsEndsWhatItLendsWhereItStands(string use)
    {
        var f = new LifetimeFragments();
        var glance = new Method("Glance", f.Int32, [new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var count = new Field("Count", f.Int32, default, default) { DeclaringType = f.Token };
        Expression value = use == "receiver"
            ? new MemberAccessExpression(HandBuiltModel.Node(), f.New(1), "Count", f.Int32, member: new FieldResult(count, f.Token, []))
            : f.Call(glance, f.New(1));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        StatementHost.EmitInPlace(value, writer, diagnostics, () => BodyEmitter.EmitSequenced(value, "this.F = ", writer, diagnostics));

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        var made = Assert.Single(Regex.Matches(emitted, @"MistOwnership\.Taken\((?<held>__e\d+) = new Token\(1\), ref (?<flag>__e\d+)\)"));
        var release = Assert.Single(Regex.Matches(emitted, $@"if \({made.Groups["flag"].Value}\)\s*\{{\s*{made.Groups["held"].Value}\.Drop\(\);"));
        var stored = emitted.IndexOf("this.F = ", StringComparison.Ordinal);
        var ends = emitted.IndexOf("finally", StringComparison.Ordinal);
        Assert.True(stored >= 0 && stored < made.Index && made.Index < ends && ends < release.Index, emitted);
    }

    [Fact]
    public void AValueStandingAmongStatementsThatLendsNothingIsWrittenBare()
    {
        var f = new LifetimeFragments();
        var value = f.Call(f.Risky);
        var writer = new CSharpWriter();

        StatementHost.EmitInPlace(value, writer, new DiagnosticBag(), () => BodyEmitter.EmitSequenced(value, "this.F = ", writer, new DiagnosticBag()));

        Assert.Equal("this.F = Sink.Risky();", writer.ToString().Trim());
    }

    [Fact]
    public void AValueThatLendsNothingStaysWhereItStood()
    {
        var f = new LifetimeFragments();
        var value = f.Call(f.Risky);
        var site = new CSharpWriter();

        var hosted = StatementHost.Emit(value, "__InitializeF", f.Int32, [], site, new DiagnosticBag());

        Assert.False(StatementHost.NeedsStatements(value));
        Assert.Null(hosted);
        Assert.Equal("Sink.Risky()", site.ToString());
    }
}