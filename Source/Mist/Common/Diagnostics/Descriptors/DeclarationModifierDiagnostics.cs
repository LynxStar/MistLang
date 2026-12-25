#pragma warning disable IDE0130 // Namespace intentionally flat so emission sites need no extra using
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static class DeclarationModifierDiagnostics
{
    public static readonly MistDiagnostic RefOnOperator = new(
        DiagnosticNumber.Mint("MIST0040"),
        Title: "Ref modifier on operator",
        Template: "The 'ref' modifier is not valid on an operator: an operator returns its result by value, and only a method can return a reference.",
        Description: "An operator declaration is marked as returning a reference, but operators always produce their result by value and reference returns are a capability of methods alone. Remove the modifier, or declare a named method if a reference-returning member is wanted.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic RefOnOperatorParameter = new(
        DiagnosticNumber.Mint("MIST0041"),
        Title: "Ref parameter on operator",
        Template: "The 'ref' modifier is not valid on parameter '{parameter}' of {operator}: an operator is applied without an argument list, so no use of it can write the 'ref' a reference argument needs. Take the parameter by value.",
        Description: "An operator parameter is declared by reference, but an operator is invoked through its symbol rather than a call, so no use site has a place to mark an operand as a reference argument. Declare the parameter by value.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("operator", SlotKind.Name)]);

    public static readonly MistDiagnostic ReadonlyRefOnOperatorParameter = new(
        DiagnosticNumber.Mint("MIST0042"),
        Title: "Readonly ref parameter on operator",
        Template: "The 'readonly ref' modifier is not valid on parameter '{parameter}' of {operator}: an operator takes its operands by value. Take the parameter by value.",
        Description: "An operator parameter is declared as a read-only reference, but operands reach an operator as copies and the syntax of an operator application has no place to pass an alias. Declare the parameter by value.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("operator", SlotKind.Name)]);

    public static readonly MistDiagnostic SealedOnOperator = new(
        DiagnosticNumber.Mint("MIST0043"),
        Title: "Sealed modifier on operator",
        Template: "The 'sealed' modifier is not valid on an operator declaration.",
        Description: "An operator is marked 'sealed', a modifier that only means something on a member that could otherwise be overridden, and operators are never virtual. Remove the modifier.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic ReadonlyOnOperator = new(
        DiagnosticNumber.Mint("MIST0044"),
        Title: "Readonly modifier on operator",
        Template: "The 'readonly' modifier is not valid on an operator declaration; use 'pure' for a pure operator.",
        Description: "An operator is marked 'readonly', which on a method promises not to mutate the receiver, and an operator has no receiver to protect. Remove the modifier, or write 'pure' if the intent is to declare the operator free of effects.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic OwnedOnOperator = new(
        DiagnosticNumber.Mint("MIST0045"),
        Title: "Owned modifier on operator",
        Template: "The 'owned' modifier is not valid on an operator declaration.",
        Description: "An operator is marked 'owned', an ownership modifier that describes how a value or receiver is held and has no meaning on an operator. Remove the modifier.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic AffineOnOperator = new(
        DiagnosticNumber.Mint("MIST0046"),
        Title: "Affine modifier on operator",
        Template: "The 'affine' modifier is not valid on an operator declaration.",
        Description: "An operator is marked 'affine', an ownership modifier that constrains how often a value may be used and has no meaning on an operator. Remove the modifier.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic RefOnField = new(
        DiagnosticNumber.Mint("MIST0047"),
        Title: "Ref modifier on field",
        Template: "The 'ref' modifier is not valid on a field: a reference is a stack-only alias, so no field can store one. Declare the field by value, or take the reference as a ref local where it is used.",
        Description: "A field is declared by reference, but a reference cannot outlive the frame that produced it and a field lives as long as its containing instance. Store the value itself in the field and create a ref local at the point of use when an alias is needed.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic StaticOnAbstractMember = new(
        DiagnosticNumber.Mint("MIST0048"),
        Title: "Static member on abstract type",
        Template: "The 'static' modifier is not valid on {kind} '{member}' of abstract type '{type}': an abstract type declares the instance members a conforming type supplies, and a static member is no part of that contract. Declare it on a concrete type instead.",
        Description: "An abstract type declares a static member, but an abstract type exists only to list the instance members a conforming type must provide, so there is no conforming type for a static member to bind to. Move the member to a concrete type, or make it an instance member of the abstract type.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic SlotBorrowWrittenRefFirst = new(
        DiagnosticNumber.Mint("MIST0511"),
        Title: "Slot borrow written ref first",
        Template: "Parameter '{parameter}' is written 'ref borrowed'; a slot borrow is written 'borrowed ref', in the order of 'readonly ref'. {remedy}",
        Description: "A parameter writes 'ref' ahead of 'borrowed'. The slot borrow, which lends the caller's storage location so the callee may change the value in place or leave another one there, is spelled 'borrowed ref', in the same order as 'readonly ref'; the other order is refused so that one spelling names it. For an owned type write 'borrowed ref', or write 'borrowed' alone to lend the object without its location. A type that is not owned takes no tier: write a bare 'ref' or 'readonly ref' for its location, or no keyword to pass the object.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic ReadonlySlotBorrow = new(
        DiagnosticNumber.Mint("MIST0559"),
        Title: "Readonly slot borrow",
        Template: "Parameter '{parameter}' is written 'readonly borrowed ref'; a slot borrow lends a location the callee may write, so it cannot be readonly. {remedy}",
        Description: "A slot borrow, 'borrowed ref', lends the caller's storage location so that the callee may change the value in place or leave a different value there; that is a write by definition, so 'readonly' contradicts it. For an owned type write 'borrowed ref' for a callee that may write the location, 'borrowed' to lend the object alone, or 'readonly ref' for a read-only view. A type that is not owned takes no tier: write a bare 'ref' or 'readonly ref' for its location, or no keyword to pass the object.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic RefWithOwned = new(
        DiagnosticNumber.Mint("MIST0560"),
        Title: "Ref with owned",
        Template: "Parameter '{parameter}' combines 'ref' with 'owned'; an owned parameter takes the value itself, so it has no caller location to alias. {remedy}",
        Description: "An 'owned' parameter consumes its argument: the callee becomes the value's one owner. A 'ref' parameter aliases the caller's storage location, which the caller still owns. The two cannot both hold, so the combination is refused. For an owned type write 'owned' for a callee that takes the value, or 'borrowed ref' for one that may leave a different value in the caller's location. A type that is not owned takes no tier: write a bare 'ref' or 'readonly ref' for its location, or no keyword to pass the object.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("remedy", SlotKind.Text)]);
}