using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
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
            return parent.Attempt(fragments.Builder, child =>
            {
                var local = new LocalVariable("n", fragments.Built.Type("Int32"));
                child.Scope.DeclareLocal(local, HandBuiltModel.Node(), fragments.Diagnostics);
                child.IntegerConstants.Set(local, constant);
                return local;
            });
        }
    }

    [Fact]
    public void NestedReportsAndRecordsArriveInOrderOnlyOnce()
    {
        var builder = fragments.Builder;
        var attempt = fragments.Binding.Attempt(builder, child =>
        {
            var first = report("First");
            _ = child.Attempt(builder, _ => report("Dropped"));
            var middle = child.Attempt(builder, _ => report("Middle")).Apply();
            return new[] { first, middle, report("Last") };
        });

        Assert.Empty(fragments.Diagnostics.Admitted);
        Assert.Empty(builder.ProgramModel.OptionalApplications.Applications);
        var chosen = attempt.Apply();
        _ = Assert.Throws<InvalidOperationException>(() => attempt.Apply());
        Assert.Equal(chosen, fragments.Diagnostics.Admitted);
        Assert.Equal(3, builder.ProgramModel.OptionalApplications.Applications.Count);

        Diagnostic report(string name)
        {
            var node = HandBuiltModel.Node();
            builder.ProgramModel.OptionalApplications.Record(fragments.Built.Type("Int32"), node);
            fragments.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.GlobalUsingUndefinedNamespace, node, null, new NameValue(name), new NameValue("Probe"));
            return fragments.Diagnostics.Admitted[^1];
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
            return parent.Attempt(fragments.Builder, child =>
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
        var index = BindingFragments.Expression(BindingFragments.Identifier("index"));
        var trial = new IndexReadings();
        trial.Made(index, target, true);

        var next = parent.IndexReadings.AsTried(trial, () =>
        {
            var discarded = read();
            var chosen = read();

            Assert.True(discarded.Bound);
            Assert.True(chosen.Apply());
            return parent.IndexReadings.Known(index, target);
        });

        Assert.Null(next);

        BindingAttempt<bool?> read()
        {
            return parent.Attempt(fragments.Builder, child => child.IndexReadings.Known(index, target), replayIndexes: true);
        }
    }
}