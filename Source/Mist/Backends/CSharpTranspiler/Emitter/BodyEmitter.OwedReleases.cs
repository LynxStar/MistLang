using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Where an async body awaits the drops it inserts. C# keeps neither a ref local nor a stack-only value across an await, so a
/// release made while one is still to be read is owed: the statement list that owes it awaits it after the first statement that
/// leaves none to be read, and on every exit, before a value declared ahead of the list is released. A pattern matched beside
/// an operand C# passes by location owes its release too, since that operand would have to outlive the suspension.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool awaitsCleanup;

    [ThreadStatic]
    private static Suspension suspension;

    [ThreadStatic]
    private static OwedReleases? owed;

    internal static bool AwaitsReleases => awaitsCleanup && !blockingAwaits && !suspension.CrossesScope;

    internal static bool AwaitsValues => AwaitsReleases && !suspension.CrossesValue;

    private readonly record struct Suspension(bool HoldsLocations, bool CrossesScope, bool CrossesValue, object? Evaluating);

    private sealed class SuspensionScope : IDisposable
    {
        private readonly Suspension outer = suspension;

        public SuspensionScope(Suspension entered)
        {
            suspension = entered;
        }

        public void Dispose()
        {
            suspension = outer;
        }
    }

    internal static void WithCleanupAwaits(bool asynchronous, object? body, Action emit)
    {
        var outer = awaitsCleanup;
        var holds = asynchronous && body is not null && HoldsLocations(body);
        using var entered = new SuspensionScope(new Suspension(holds, CrossesScope: false, CrossesValue: holds, Evaluating: body as Expression));
        awaitsCleanup = asynchronous;
        try
        {
            emit();
        }
        finally
        {
            awaitsCleanup = outer;
        }
    }

    internal static void EmitAwaitingBlock(Block body, IEnumerable<string> parameterNames, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var timer = EmissionProfile.Body();

        WithCleanupAwaits(true, body, () => EmitOwing(true, writer, owing => EmitBlock(body, parameterNames, owing, diagnostics)));
    }

    internal static string? Owed()
    {
        if(owed is null || blockingAwaits)
        {
            return null;
        }

        owed.IsPending = true;
        return owed.Name ??= TemporaryName();
    }

    internal static string StaticUnlessOwing(string release)
    {
        return owed?.Name is { } name && release.Contains($"Owe({name},", StringComparison.Ordinal) ? "" : "static ";
    }

    private static void EmitOwing(bool asynchronous, CSharpWriter writer, Action<CSharpWriter> emit)
    {
        var outer = owed;
        var body = new OwedReleases();
        owed = asynchronous ? body : null;
        var emitted = writer.Fork();
        try
        {
            emit(emitted);
        }
        finally
        {
            owed = outer;
        }

        if(body.Name is not { } name)
        {
            writer.Append(emitted.ToString());
            return;
        }

        LifetimeLowering.RequireRuntime();
        writer.WriteLine($"var {name} = new {TypeNames.Of("System.Collections.Generic.List")}<{TypeNames.Of("System.Threading.Tasks.Task")}>();");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Append(emitted.ToString());
        writer.WriteLine("}");
        writer.WriteLine("finally");
        using(writer.Block())
        {
            writer.WriteLine(AwaitedOwing(name));
        }
    }

    private static string AwaitedOwing(string name)
    {
        return $"await {TypeNames.Of("System.Threading.Tasks.Task")}.WhenAll({name});";
    }

    private static void EmitSettled(CSharpWriter writer)
    {
        if(owed is { Name: { } name, IsPending: true } list && AwaitsReleases)
        {
            list.IsPending = false;
            writer.WriteLine(AwaitedOwing(name));
        }
    }

    private sealed class OwedReleases
    {
        public string? Name { get; set; }

        public bool IsPending { get; set; }
    }

    private static SuspensionScope BetweenStatements()
    {
        return new SuspensionScope(suspension with { CrossesValue = suspension.HoldsLocations, Evaluating = null });
    }

    private static SuspensionScope BeforeReading(IEnumerable<object> later)
    {
        return new SuspensionScope(suspension with { CrossesScope = suspension.CrossesScope || (suspension.HoldsLocations && ReadsOuterLocation(later)) });
    }

    private static SuspensionScope Evaluating(Statement statement)
    {
        if(!awaitsCleanup)
        {
            return new SuspensionScope(suspension);
        }

        var held = statement switch
        {
            ForEachStatement loop => RefStructs.Is(loop.Collection.Type) || (suspension.HoldsLocations && ReadsOuterLocation([loop])),
            ForStatement loop => suspension.HoldsLocations && ReadsOuterLocation(new object?[] { loop.Condition, loop.Iterator, loop.Body }.OfType<object>()),
            WhileStatement loop => (suspension.HoldsLocations && ReadsOuterLocation([loop])) || BindsStackOnly(loop.Condition),
            IfStatement branch => BindsStackOnly(branch.Condition),
            WithBlockStatement scope => RefStructs.Is(scope.Value.Type),
            _ => false,
        };
        return new SuspensionScope(suspension with
        {
            CrossesScope = suspension.CrossesScope || held,
            CrossesValue = suspension.HoldsLocations && Evaluated(statement).Any(HoldsLocations),
            Evaluating = statement,
        });
    }

    private static SuspensionScope WithinHelper(bool asynchronous)
    {
        return new SuspensionScope(suspension with { CrossesScope = suspension.CrossesScope || !asynchronous });
    }

    private static IEnumerable<object> Evaluated(object evaluating)
    {
        return evaluating switch
        {
            Expression => [evaluating],
            Block or LocalFunctionStatement => [],
            _ => BodyWalker.ChildrenOf(evaluating).Where(child => child is not Block and not IfStatement),
        };
    }

    private static bool BindsStackOnly(object node)
    {
        return BodyWalker.DescendantsAndSelf(node).Any(found => found is Pattern { Binding: { } binding } && RefStructs.Is(binding.Type));
    }

    private static bool ReadsOuterLocation(IEnumerable<object> nodes)
    {
        var read = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var declared = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        foreach(var node in nodes.SelectMany(BodyWalker.DescendantsAndSelf))
        {
            if(node is LocalReferenceExpression { Local: var local })
            {
                _ = read.Add(local);
            }

            declared.UnionWith(node switch
            {
                LocalDeclarationStatement declaration => [declaration.Local],
                TupleDeconstructionStatement deconstruction => deconstruction.Targets,
                ForEachStatement loop => [loop.Variable],
                WithBlockStatement { Binding: { } binding } => [binding],
                Pattern { Binding: { } binding } => [binding],
                _ => ImmutableArray<LocalVariable>.Empty,
            });
        }

        return read.Any(local => !declared.Contains(local) && IsLocation(local));
    }

    private static bool HoldsLocations(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            LocalReferenceExpression { Local: var local } => IsLocation(local),
            LocalDeclarationStatement { Local: var local } => RefStructs.Is(local.Type),
            Pattern { Binding: { } binding } => RefStructs.Is(binding.Type),
            ForEachStatement loop => RefStructs.Is(loop.Collection.Type),
            _ => false,
        });
    }

    private static bool IsLocation(LocalVariable local)
    {
        var tiers = LocalTiers.Current;
        return local.IsRef || RefStructs.Is(local.Type)
            || StructLeases.Of(local, tiers, addressable: true, asynchronous: false) is StructLease.Location or StructLease.ReadonlyLocation
            || StructLeases.PatternUsesLocation(local, tiers, switchHoldsValue: false);
    }

    private static bool AwaitsEndingValue(Expression expression)
    {
        return AwaitsValues && LifetimeLowering.Active.EndsAtStatement(expression) && DropInsertion.AwaitsDrop(EndedValues.Owed(expression).Type);
    }

    private static bool AwaitsPatternDrop(object test)
    {
        return AwaitsValues && LifetimeLowering.Active.BindingAt(test) is { } lifetime && AwaitsHeldDrop(lifetime.Site.Binding.Type);
    }

    private static bool AwaitsHeldEnd(IMistType type)
    {
        return !blockingAwaits && (TaskResult.Awaits(type) || AwaitsHeldDrop(type));
    }

    private static bool AwaitsHeldDrop(IMistType type)
    {
        return AwaitsValues && DropInsertion.AwaitsDrop(type) && suspension.Evaluating is { } evaluating
            && !Evaluated(evaluating).SelectMany(BodyWalker.DescendantsAndSelf)
                .Any(node => node is Expression operand && (RefStructs.Is(operand.Type) || LendingConvention.LendsStorage(operand.Type)));
    }
}