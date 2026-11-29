#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic AsyncOwnedResult = new(
        DiagnosticNumber.Mint("MIST0600"),
        Title: "Async result of an owned type",
        Template: "The result of {what} is the owned value type '{type}': its task may be awaited more than once, and every await would hand out the same value, which can have only one owner.",
        Description: "An async member, local function, lambda or block produces a 'Task', and a 'Task' may be awaited any number of times, each await answering the same result. An owned value has exactly one owner, so it cannot be the result of a task until generic disciplines let a task follow its result's discipline (ownership-v3 Gap G3). Return a value that is not owned, such as a copyable summary of the owned value, or keep the owned value in the caller and lend it to the async member.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("what", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic PendingTaskEscapes = new(
        DiagnosticNumber.Mint("MIST0601"),
        Title: "Pending task escapes its lease",
        Template: "Cannot {action} {task}: it holds a lease of '{lender}' until it is awaited, and the lease ends where '{lender}' does, so the task cannot leave the scope that awaits it.{reading? {reading}.}",
        Description: "A lease passed to an async member lasts until the task the call produces is awaited, and the lender stays lent until then. A call of a member that reads an owned value from context passes such a lease of the value in context too. The compiler follows that task only while a local of this body holds it, so a task that still holds a lease cannot be returned, stored, passed to another member or captured by a closure: nothing would prove it is awaited before the lender is used again or goes out of scope. Await the task in the scope that made it, or pass the async member a value it may keep.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("task", SlotKind.Name), new Slot("lender", SlotKind.Name), new Slot("reading", SlotKind.Optional, SlotKind.Text)]);

    public static readonly MistDiagnostic LinearTaskOutlivesLender = new(
        DiagnosticNumber.Mint("MIST0602"),
        Title: "Linear task outlives its lender",
        Template: "Task '{holder}' holds a lease of '{lender}', which goes out of scope first: the task must complete there, and completing a linear task consumes it while '{holder}' still holds it.",
        Description: "A lease passed to an async member lasts until the task is awaited, and no later than the end of the scope of the value it lends. When that scope ends first, the task is completed there. A relevant task may be awaited again afterwards, but a linear task, such as a 'ValueTask', is consumed by completing it, so its holder would be left holding nothing. Await the task before the end of the block that declares the lender, or declare the lender in the scope that holds the task.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("holder", SlotKind.Name), new Slot("lender", SlotKind.Name)]);

    public static readonly MistDiagnostic AsyncLocationUncapturable = new(
        DiagnosticNumber.Mint("MIST0603"),
        Title: "Task body holds a storage location",
        Template: "Cannot use '{subject}' in {task}: {reason}, and the C# backend runs a task body in a lambda, which cannot hold a storage location of the frame that made it. This is a limit of the C# backend, not a rule of Mist.",
        Description: "A lift or an async block runs its body in a task, and the C# backend gives that task a lambda, which captures the variables it uses. A lambda cannot capture a 'ref' parameter, a 'ref' local, a parameter or receiver passed by location, or the 'this' of a struct, because each of them is a storage location of the frame that made the task and may be gone before the task runs. Copy the value into a local first, pass it to the call by value, or make the call synchronous.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("subject", SlotKind.Name), new Slot("task", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);
}