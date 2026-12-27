using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The Standard task types spelled as the CLR's own, which is what <c>await</c> and every framework
/// API expect -- a structurally identical duplicate would satisfy neither.
/// <para>
/// THE VOID CASE COLLAPSES TO THE NON-GENERIC TASK. Mist models "a task with no result" as a task of
/// void, so one declaration covers both and <c>async void</c> needs no second rule; C# splits them into
/// two types instead, and a task of Void is not one of them.
/// </para>
/// </summary>
internal static class TaskProjection
{
    /// <summary>
    /// The C# spelling of a task construction, or null when the definition is not one. The result type
    /// is emitted through the caller's own <paramref name="emit"/> so a nested construction takes the
    /// same route this one did.
    /// </summary>
    public static string? Emit(ConstructedType constructed, Func<IMistType, string> emit)
    {
        if(!TaskResult.IsTask(constructed) || ClrSpelling.Spelling(constructed.Definition, TypeNames.Of) is not { } clrName)
        {
            return null;
        }

        var result = constructed.TypeArguments[0];

        return OptionalUnion.IsVoid(result) ? clrName : $"{clrName}<{emit(result)}>";
    }

    /// <summary>
    /// <c>Task.Run</c> has an overload that unwraps the task its lambda returns, which C# prefers unless the call says what
    /// the outer task holds.
    /// </summary>
    public static string RunArgument(IMistType task)
    {
        return TaskResult.Of(TypeNameEmitter.Closed(task)) is { } held && (OptionalUnion.InnerType(held) ?? held) is var inner
            && TaskResult.IsTask(inner) && !TaskResult.IsValueTask(inner)
                ? $"<{TypeNameEmitter.Emit(held)}>"
                : "";
    }
}