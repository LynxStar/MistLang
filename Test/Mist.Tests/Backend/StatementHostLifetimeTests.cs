using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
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
}