using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The cells an async member holds its caller's locations in (<see cref="Cells"/>). A cell is a <c>StrongBox</c>, whose
/// <c>Value</c> is a field, so <c>ref p.Value</c> lends it on, and which every assembly names alike, so a cell crosses a
/// project reference. A call lends each location into a cell and writes the cell back before its task completes: through a
/// delegate the task runs when it ends, where the location can be captured, and otherwise by completing the task at the call
/// and writing back through a <c>ref</c>, which a delegate cannot hold.
/// </summary>
internal static class CellEmitter
{
    public const string Receiver = "@this";

    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static (LocalVariable Local, bool Located, bool Celled)? extensionReceiver;

    [ThreadStatic]
    private static HashSet<LocalVariable>? references;

    private static CloneDerivation Clones => CloneDemand.Clones ?? OwnedSlots.Clones;

    public static void Reset()
    {
        used = false;
        references = null;
    }

    public static bool Used()
    {
        return used;
    }

    public static string Type(IMistType held)
    {
        return $"System.Runtime.CompilerServices.StrongBox<{TypeNameEmitter.Emit(held)}>";
    }

    public static string Helper(string name)
    {
        used = true;
        return $"MistCells.{name}";
    }

    public static bool Holds(LocalVariable local)
    {
        return (local.Parameter is { } parameter && PendingTasks.InCell(parameter)) || (extensionReceiver is { Celled: true } held && ReferenceEquals(held.Local, local));
    }

    public static string Read(LocalVariable local)
    {
        return Holds(local) ? $"{LocalNames.Of(local)}.Value"
            : local.IsContextBound && InPlace(local.Type) ? Installed(local.Type, LocalNames.Of(local))
            : LocalNames.Of(local);
    }

    /// <summary>
    /// A context value held by location (<see cref="LentLocationDecision.InstalledByLocation"/>) is read in the box the
    /// context holds it in, so a change made through any of its bindings reaches the one value the <c>with</c> scope releases.
    /// </summary>
    public static string Installed(IMistType type, string box)
    {
        return Requirement.Unrefined(type) is TypeParameter ? $"{Helper("Located")}<{TypeNameEmitter.Emit(type)}>(ref {box})"
            : $"System.Runtime.CompilerServices.Unsafe.Unbox<{TypeNameEmitter.Emit(type)}>({box})";
    }

    public static bool InPlace(IMistType key)
    {
        return LentLocationDecision.InstalledByLocation(key, Clones);
    }

    public static LocalVariable? Reinstalled(WithBlockStatement scope)
    {
        return LentLocationDecision.Reinstalled(scope, Clones);
    }

    public static LocalVariable? ExtensionReceiver => extensionReceiver?.Local;

    public static IDisposable Receiving(LocalVariable? receiver, bool located, bool celled)
    {
        var outer = extensionReceiver;
        extensionReceiver = receiver is null ? null : (receiver, located, celled);
        return new Scope(() => extensionReceiver = outer);
    }

    public static void ByReference(LocalVariable local)
    {
        _ = (references ??= new(ReferenceEqualityComparer.Instance)).Add(local);
    }

    public static bool Capturable(Expression location)
    {
        return OwnershipAnalyzer.Unwrapped(location) switch
        {
            MemberAccessExpression { Member: FieldResult found } when found.Field.Modifiers.IsStatic => true,
            MemberAccessExpression { Member: FieldResult, Receiver: var holder } => Capturable(holder),
            FieldReferenceExpression { Field: var field } => field.Modifiers.IsStatic || field.DeclaringType is not StructType || ReceiverSpelling.Celled,
            ThisExpression self => !ThisTiers.IsValue(Requirement.Unrefined(self.Type)) || ReceiverSpelling.Celled,
            LocalReferenceExpression { Local: var local } => Unlocated(local),
            IndexExpression { Indexer: null, Receiver: var array, Index: var index } => Capturable(array) && (index is LiteralExpression || Capturable(index)),
            _ => false,
        };
    }

    private static bool Unlocated(LocalVariable local)
    {
        if(Holds(local))
        {
            return true;
        }

        if(local.IsRef || (references is { } held && held.Contains(local)) || (extensionReceiver is { Located: true } receiver && ReferenceEquals(receiver.Local, local)))
        {
            return false;
        }

        return local.Parameter is not { } parameter || PendingTasks.ByValue(parameter) || !LendingConvention.PassesLocation(parameter);
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine("internal static class MistCells");

        using(writer.Block())
        {
            string[] helpers =
            [
                "public static System.Runtime.CompilerServices.StrongBox<T> Lend<T>(T value, out System.Runtime.CompilerServices.StrongBox<T> cell) { cell = new System.Runtime.CompilerServices.StrongBox<T>(value); return cell; }",
                "public static T Hold<T>(T value, out T held) { held = value; return value; }",
                "public static ref T Located<T>(ref object held) { if (typeof(T).IsValueType) { return ref System.Runtime.CompilerServices.Unsafe.As<System.Runtime.CompilerServices.StrongBox<T>>(held).Value; } return ref System.Runtime.CompilerServices.Unsafe.As<object, T>(ref held); }",
                "public static T Then<A, T>(A first, T value) { _ = first; return value; }",
                "public static R Back<R, T>(R completed, System.Runtime.CompilerServices.StrongBox<T> cell, ref T slot) { slot = cell.Value!; return completed; }",
                "public static async System.Threading.Tasks.Task WriteBack<T>(System.Threading.Tasks.Task task, System.Runtime.CompilerServices.StrongBox<T> cell, System.Action<T> back) { try { await task; } finally { back(cell.Value!); } }",
                "public static async System.Threading.Tasks.Task<R> WriteBack<R, T>(System.Threading.Tasks.Task<R> task, System.Runtime.CompilerServices.StrongBox<T> cell, System.Action<T> back) { try { return await task; } finally { back(cell.Value!); } }",
            ];

            foreach(var helper in helpers)
            {
                writer.WriteLine(helper);
            }
        }
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose()
        {
            restore();
        }
    }
}