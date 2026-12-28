using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private readonly Dictionary<string, LoweredLocal> contexts = [];

    private void BindContexts(Method declaration)
    {
        foreach(var binding in declaration.ContextBindingsList)
        {
            var key = facts.Closing.Apply(binding.ContextType, null);
            var type = Close(key);
            _ = Supported(type, "context");
            var local = new LoweredLocal(binding.Identifier, type, LoweredLocalKind.Declared, binding);
            contexts.Add(binding.Identifier, local);
            Emit(new Declare(binding, local, new Read(binding, new StaticPlace(binding, new ContextCell(key), type))));
        }
    }

    private void Install(StepScope frame, WithBlockStatement scope)
    {
        var plan = facts.Content.Of(scope);
        ReadCaptures(frame, plan);
        var key = plan.ContextKey!;
        var type = Close(key);
        _ = Supported(type, "context");
        var local = new LoweredLocal(scope.Binding?.Name ?? "installed", type, LoweredLocalKind.Declared, scope);
        if(scope.Binding is { } binding)
        {
            locals[binding] = local;
        }

        var place = new LocalPlace(scope, local);
        var (owner, release) = duties.Installation(scope);
        var loans = PrepareLoans(frame, scope.Value);
        if(loans.Count == 0)
        {
            Emit(new Declare(scope, local, Entering(frame, scope.Value, type)));
        }
        else
        {
            Emit(new Declare(scope, local, null));
            if(release.IsOwed)
            {
                HoldUntilExit(frame, scope, owner, place, release.IsGuarded, acquired: false);
            }

            WithLoans(frame, scope.Value, loans, () =>
            {
                Emit(new Store(scope, place, Hold(Entering(frame, scope.Value, type))));
                if(release.IsOwed)
                {
                    Acquired(scope, owner);
                }
            });
        }

        if(release.IsOwed && loans.Count == 0)
        {
            HoldUntilExit(frame, scope, owner, place, release.IsGuarded, true);
        }

        var cell = new StaticPlace(scope, new ContextCell(key), type);
        var previous = Capture(new Read(cell.Member, cell));
        Emit(new Store(scope, cell, new LocalValue(scope, local)));
        var body = Scope(scope.Body, () => LowerStatements(frame, scope.Body.Statements));
        Emit(new OnExit(scope, body, Scope(scope, () => Emit(new Store(scope, cell, previous)))));
    }
}