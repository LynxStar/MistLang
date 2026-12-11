using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The operators of intrinsic types that emitted C# has called, each with the type arguments its call
/// was spelled with. A call is recorded where its text is written, so the helpers written into
/// MistIntrinsics are exactly the ones some emitted call names: binding selects operators in bodies that
/// are never emitted, and a helper's own body is emitted text whose calls are recorded in turn.
/// </summary>
internal sealed class CarriedOperatorUses
{
    [ThreadStatic]
    private static CarriedOperatorUses? active;

    private readonly Dictionary<Operator, HashSet<string>> seen = new(ReferenceEqualityComparer.Instance);

    private readonly Queue<Use> pending = new();

    public static IDisposable Enter()
    {
        var enclosing = active;
        active = new CarriedOperatorUses();
        return new Scope(enclosing);
    }

    public static void Record(Operator op, IReadOnlyList<IMistType> arguments)
    {
        if(active is not { } uses)
        {
            return;
        }

        var name = arguments.Count > 0 ? UnionSpecialization.Name(op.Name, arguments) : op.Name;

        if(!uses.seen.TryGetValue(op, out var names))
        {
            names = new HashSet<string>(StringComparer.Ordinal);
            uses.seen[op] = names;
        }

        if(names.Add(name))
        {
            uses.pending.Enqueue(new Use(op, arguments, name));
        }
    }

    public static bool AnyPending()
    {
        return active is { pending.Count: > 0 };
    }

    public static bool TryTake(out Use use)
    {
        if(active is { } uses && uses.pending.TryDequeue(out var next))
        {
            use = next;
            return true;
        }

        use = default!;
        return false;
    }

    internal sealed record Use(Operator Operator, IReadOnlyList<IMistType> Arguments, string Name);

    private sealed class Scope(CarriedOperatorUses? enclosing) : IDisposable
    {
        public void Dispose()
        {
            active = enclosing;
        }
    }
}