#pragma warning disable IDE0130 // Namespace intentionally flat so emission sites need no extra using
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic MissingContext = new(
        DiagnosticNumber.Mint("MIST0129"),
        Title: "Missing context",
        Template: "{kind} '{member}' requires context of type '{contextType}', but no matching context declaration is in scope.",
        Description: "A callable or type asks for a context value through its 'with' clause, and nothing in the enclosing scopes binds a value of that type at the use site. Bind the value with a context declaration in an enclosing scope, or add the same 'with' clause to the enclosing callable so the requirement is passed up to its callers.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("contextType", SlotKind.Type)]);

    public static readonly MistDiagnostic DuplicateContextBinding = new(
        DiagnosticNumber.Mint("MIST0130"),
        Title: "Duplicate context binding",
        Template: "{kind} '{member}' has duplicate context binding for type '{contextType}': '{previousBinding}' already binds it.",
        Description: "A callable or type binds two context values of the same type, so a requirement for that type would have two candidates and no rule for choosing between them. Remove one of the bindings, or give the two values distinct types.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("contextType", SlotKind.Type), new Slot("previousBinding", SlotKind.Name)]);

    public static readonly MistDiagnostic ContextTypeNotNameable = new(
        DiagnosticNumber.Mint("MIST0131"),
        Title: "Context type not nameable",
        Template: "Cannot determine a context type from this expression: its type '{type}' holds an anonymous type, which no `with` clause can name.",
        Description: "The value offered as context has a type built from an anonymous type, and a context requirement can only be written for a type that has a spelling. Give the value a declared type, for instance by projecting the anonymous members into a named struct or class.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic ContextVariableNotReassignable = new(
        DiagnosticNumber.Mint("MIST0132"),
        Title: "Context variable not reassignable",
        Template: "Context-bound variable '{variable}' is not reassignable{consequence}.",
        Description: "A variable introduced by a context declaration was assigned after its binding, but a context value is fixed for the scope that binds it so every consumer observes the same instance. Compute the final value before binding it, or copy it into an ordinary local if a mutable version is needed.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("variable", SlotKind.Name), new Slot("consequence", SlotKind.Name)]);

    public static readonly MistDiagnostic ContextContractNotMet = new(
        DiagnosticNumber.Mint("MIST0133"),
        Title: "Context contract not met",
        Template: "Method '{member}' on type '{type}' must declare the same `with` clauses as the slot it fills on abstract '{abstractType}': {differences}.",
        Description: "A method filling an abstract slot requires different context than the slot advertises, so a caller holding only the abstract type could not know what to supply. Make the implementing method's context requirements identical to the slot's, or amend the abstract declaration.",
        Category: DiagnosticCategory.Eff,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("abstractType", SlotKind.Type), new Slot("differences", SlotKind.Name)]);

    public static readonly MistDiagnostic OwnedContextReadBySlotFill = new(
        DiagnosticNumber.Mint("MIST0612"),
        Title: "Owned context read by slot fill",
        Template: "'{member}' fills .NET slot '{slot}' and reads a '{contextType}' from context through '{through}': .NET may call it when no with scope has that value installed, or while it is lent.",
        Description: "A member that fills a slot of a .NET base class or implements a member of a .NET-declared interface is called by .NET code, which holds no lease of an owned value in context, so the member may run when nothing installs the value, after the with scope has released it, or while another use of it is pending. Pass the value as a parameter instead, install it with a with scope inside the member, or keep the read out of the member .NET calls.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("slot", SlotKind.Name), new Slot("contextType", SlotKind.Type), new Slot("through", SlotKind.Name)]);

    public static readonly MistDiagnostic ContextReadTierInsufficient = new(
        DiagnosticNumber.Mint("MIST0620"),
        Title: "Insufficient access for context read",
        Template: "Cannot supply context of type '{contextType}' to {consumer}: {holder} provides {available} access, and the context read needs {required} access.",
        Description: "The value in scope for an owned context read provides less access than the consumer needs. Install a value at a tier that allows the read, or reduce the access the consumer needs.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("contextType", SlotKind.Type), new Slot("consumer", SlotKind.Name), new Slot("holder", SlotKind.Name), new Slot("available", SlotKind.Enum), new Slot("required", SlotKind.Enum)]);
}