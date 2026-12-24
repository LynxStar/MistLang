using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The default factories one registry writes. The factory of a <c>Box</c> of a <c>Box</c> passes the inner one's, so a
/// generic that nests itself would have every closing write all the shallower ones again: a text that grows with the
/// square of the depth, and lambdas nested until C# runs out of stack. Within this scope each closed type's factory is
/// written once, and one nested deeper than <see cref="Inlined"/> is read from the entry that supplies it, where one
/// does. Shallower ones stay inline, so only a registry whose closings nest that far is written differently.
/// </summary>
internal sealed class NestedFactories : IDisposable
{
    private const int Inlined = 16;

    [ThreadStatic]
    private static NestedFactories? current;

    private readonly NestedFactories? enclosing = current;
    private readonly Func<IMistType, string, string?>? supplied;
    private readonly Dictionary<IMistType, (string? Text, int Depth)> whole = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IMistType, string?> shared = new(ReferenceEqualityComparer.Instance);
    private bool shares;
    private int depth;

    private NestedFactories(Func<IMistType, string, string?>? supplied)
    {
        this.supplied = supplied;
        shares = supplied is not null;
        current = this;
    }

    public static IDisposable Enter(Func<IMistType, string, string?>? supplied = null)
    {
        return new NestedFactories(supplied);
    }

    public static string? Of(IMistType type, Func<string?> write)
    {
        return current is not { } scope || TypeParameterReach.Collect(type).Count > 0 ? write()
            : scope.shares ? scope.Shared(type, write) : scope.Whole(type, write).Text;
    }

    public void Dispose()
    {
        current = enclosing;
    }

    private string? Shared(IMistType type, Func<string?> write)
    {
        if(!shared.TryGetValue(type, out var factory))
        {
            shares = false;
            var (text, nested) = Whole(type, write);
            shares = true;
            factory = nested <= Inlined ? text : supplied!(type, text!) ?? write();
            shared[type] = factory;
        }

        return factory;
    }

    private (string? Text, int Depth) Whole(IMistType type, Func<string?> write)
    {
        if(!whole.TryGetValue(type, out var factory))
        {
            var outer = depth;
            depth = 0;
            var text = write();
            factory = (text, text is null ? 0 : depth + 1);
            depth = outer;
            whole[type] = factory;
        }

        depth = Math.Max(depth, factory.Depth);
        return factory;
    }
}