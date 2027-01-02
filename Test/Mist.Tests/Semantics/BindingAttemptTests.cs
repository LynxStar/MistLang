using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class BindingAttemptTests
{
    private readonly BindingFragments fragments = new();

    [Fact]
    public void OnlyTheChosenSymbolsAndTheirFactsReachTheParent()
    {
        var parent = fragments.Binding;
        var first = attempt(3);
        var second = attempt(5);

        Assert.Empty(parent.Scope.Locals);
        Assert.False(parent.IntegerConstants.TryGetValue(first.Bound, out _));
        Assert.Same(first.Bound, first.Apply());
        Assert.Same(first.Bound, parent.Scope.Locals["n"]);
        Assert.True(parent.IntegerConstants.TryGetValue(first.Bound, out var value));
        Assert.Equal((Int128)3, value);
        Assert.False(parent.IntegerConstants.TryGetValue(second.Bound, out _));

        BindingAttempt<LocalVariable> attempt(int constant)
        {
            return parent.Attempt(fragments.Builder, (child, builder) =>
            {
                var local = new LocalVariable("n", fragments.Built.Type("Int32"));
                child.Scope.DeclareLocal(local, HandBuiltModel.Node(), builder.Diagnostics);
                child.IntegerConstants.Set(local, constant);
                return local;
            });
        }
    }

    [Fact]
    public void NestedReportsAndRecordsArriveInOrderOnlyOnce()
    {
        var builder = fragments.Builder;
        var attempt = fragments.Binding.Attempt(builder, (child, trial) =>
        {
            var first = report(trial, "First");
            _ = child.Attempt(trial, (_, nested) => report(nested, "Dropped"));
            var middle = child.Attempt(trial, (_, nested) => report(nested, "Middle")).Apply();
            return new[] { first, middle, report(trial, "Last") };
        });

        Assert.Empty(fragments.Diagnostics.Admitted);
        Assert.Empty(builder.ProgramModel.OptionalApplications.Applications);
        var chosen = attempt.Apply();
        _ = Assert.Throws<InvalidOperationException>(() => attempt.Apply());
        Assert.Equal(chosen, fragments.Diagnostics.Admitted);
        Assert.Equal(3, builder.ProgramModel.OptionalApplications.Applications.Count);

        Diagnostic report(BuilderContext destination, string name)
        {
            var node = HandBuiltModel.Node();
            destination.ProgramModel.OptionalApplications.Record(fragments.Built.Type("Int32"), node);
            destination.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.GlobalUsingUndefinedNamespace, node, null, new NameValue(name), new NameValue("Probe"));
            return destination.Diagnostics.Admitted[^1];
        }
    }

    [Fact]
    public void IndependentArgumentWritesReachTheEnclosingScopeTogether()
    {
        var parent = fragments.Binding;
        var type = fragments.Built.Type("Int32");
        var left = new LocalVariable("left", type);
        var right = new LocalVariable("right", type);
        var untouched = new LocalVariable("untouched", type);
        parent.Scope.Narrow(left, type);
        parent.Scope.Narrow(right, type);
        parent.Scope.Narrow(untouched, type);

        var first = write(left);
        var second = write(right);
        _ = write(untouched);
        _ = first.Apply();
        _ = second.Apply();
        parent.Scope.Settle();

        Assert.Null(BodyScope.NarrowedIn(parent.Scope, left));
        Assert.Null(BodyScope.NarrowedIn(parent.Scope, right));
        Assert.Same(type, BodyScope.NarrowedIn(parent.Scope, untouched));

        BindingAttempt<LocalVariable> write(LocalVariable local)
        {
            return parent.Attempt(fragments.Builder, (child, _) =>
            {
                BodyScope.Forget(child.Scope, local);
                return local;
            }, nestedScope: true);
        }
    }

    [Fact]
    public void ARejectedAttemptCannotConsumeTheNextIndex()
    {
        var parent = fragments.Binding;
        var target = fragments.Built.Type("Int32");
        var index = ParsedSyntax.Expression("index");
        var trial = new IndexReadings();
        trial.Made(index, target, true);

        var replay = parent.Replaying(trial);
        var discarded = read();
        var chosen = read();

        Assert.True(discarded.Bound);
        Assert.True(chosen.Apply());
        Assert.Null(replay.IndexReadings.Known(index, target));

        BindingAttempt<bool?> read()
        {
            return replay.Attempt(fragments.Builder, (child, _) => child.IndexReadings.Known(index, target), replayIndexes: true);
        }
    }

    [Fact]
    public void TheParentResolverStillUsesItsOwnRecordsAndDiagnosticsDuringATrial()
    {
        var builder = fragments.Builder;
        var parent = fragments.Binding;
        var node = HandBuiltModel.Node();
        var attempt = parent.Attempt(builder, (child, trial) =>
        {
            _ = trial.Resolver.ResolveNamedType("String", child.Scope, node);
            _ = trial.Resolver.ResolveNamedType("Missing", child.Scope, node);
            Assert.Empty(builder.ProgramModel.TypeNamings.Namings);
            Assert.Empty(builder.Diagnostics.Admitted);
            _ = builder.Resolver.ResolveNamedType("Int32", parent.Scope, node);
            _ = builder.Resolver.ResolveNamedType("Absent", parent.Scope, node);
            Assert.Same(fragments.Built.Type("String"), Assert.Single(trial.ProgramModel.TypeNamings.Namings).Named);
            return Assert.Single(trial.Diagnostics.Admitted);
        });

        _ = Assert.Single(builder.Diagnostics.Admitted);
        Assert.Same(fragments.Built.Type("Int32"), Assert.Single(builder.ProgramModel.TypeNamings.Namings).Named);
        Assert.Same(attempt.Apply(), builder.Diagnostics.Admitted[1]);
        Assert.Equal(2, builder.ProgramModel.TypeNamings.Namings.Count);
    }

    [Fact]
    public void ImportAmbiguityBelongsToTheRequestingResolver()
    {
        foreach(var ns in new[] { "First", "Second" })
        {
            _ = fragments.Built.Model.RegisterType(new ClassType("Item", ns, fragments.Types, null, null));
            fragments.Types.DeclareImport(ns);
        }

        var trial = fragments.Binding.Attempt(fragments.Builder, (child, builder) =>
            builder.Resolver.ResolveNamedType("Item", child.Scope, HandBuiltModel.Node()));

        Assert.True(trial.Failed);
        Assert.Empty(fragments.Diagnostics.Admitted);
        _ = trial.Apply();
        Assert.Same(ProgramModelDiagnostics.AmbiguousType, Assert.Single(fragments.Diagnostics.Admitted).Descriptor);
    }

    [Fact]
    public void ADiscardedAttemptDoesNotConsumeAnOwnedFailureDuringCloneReplay()
    {
        var node = HandBuiltModel.Node();
        var source = fragments.Binding.Attempt(fragments.Builder, report).Apply();
        using(fragments.Diagnostics.ReplayOwnedFailures())
        {
            var dropped = fragments.Binding.Attempt(fragments.Builder, report);
            var kept = fragments.Binding.Attempt(fragments.Builder, report);
            Assert.Same(source, dropped.Bound);
            Assert.Same(source, kept.Apply());
            Assert.NotSame(source, report(fragments.Binding, fragments.Builder));
        }

        Diagnostic report(BindingContext _, BuilderContext builder)
        {
            ProjectedWithholding.Report(builder.Diagnostics, ProgramModelDiagnostics.UnresolvedIdentifier, node, [], new NameValue("Missing"));
            return builder.Diagnostics.Admitted[^1];
        }
    }

    [Fact]
    public void AnInnerWinnerChangesOnlyItsEnclosingViewAcrossALocalFunction()
    {
        var outer = fragments.Binding;
        var type = fragments.Built.Type("Int32");
        var local = new LocalVariable("n", type);
        outer.Scope.Narrow(local, type);
        var body = new BindingContext(new BodyScope(new MemberScope(outer.Scope)), null, outer);
        var trial = body.Attempt(fragments.Builder, (child, builder) =>
        {
            var enclosing = Assert.IsType<BodyScope>(child.Scope.Parent!.Parent);
            var inner = child.Attempt(builder, (nested, _) =>
            {
                BodyScope.Forget(nested.Scope, local);
                return nested.Scope.Identity;
            });
            Assert.Same(body.Scope, inner.Apply());
            enclosing.Settle();
            Assert.Null(BodyScope.NarrowedIn(child.Scope, local));
            Assert.Same(type, BodyScope.NarrowedIn(outer.Scope, local));
            return child.Scope.Identity;
        });

        Assert.Same(body.Scope, trial.Bound);
        outer.Scope.Settle();
        Assert.Same(type, BodyScope.NarrowedIn(outer.Scope, local));
    }
}