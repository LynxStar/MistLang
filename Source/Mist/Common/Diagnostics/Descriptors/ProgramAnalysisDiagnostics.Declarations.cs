#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic OrdinaryBaseOfOwnedType = new(
        DiagnosticNumber.Mint("MIST0553"),
        Title: "Owned type with ordinary base",
        Template: "Owned type '{type}' names the ordinary base class '{baseType}'. Inside the base's members 'this' would be a shared reference to an owned value. {remedy}",
        Description: "An owned type is owned from its creation, and every member it inherits runs with 'this' as that owned value. A base class that is not itself owned was written for shared references, so its members could hand 'this' out as one. Where the base and every class it derives from are Mist classes that are not relevant, declare them 'owned', 'linear' or 'affine'; a .NET or relevant base cannot be, so remove it from the owned type's declaration.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("baseType", SlotKind.Type), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic TierOnOrdinaryType = new(
        DiagnosticNumber.Mint("MIST0554"),
        Title: "Tier on ordinary type",
        Template: "{kind} '{member}' is written '{tier}', but its type '{type}' is an ordinary type: only an owned type can be owned, borrowed or frozen. {remedy}",
        Description: "The tiers 'owned', 'borrowed', 'borrowed ref' and 'frozen' each promise something only an owner can prove, and an ordinary type has no owner: any number of shared references may reach its values. So no local, parameter, result, field or 'this' of an ordinary type carries one. A union, optional or tuple is ordinary unless a member, directly or inside a nested union, optional or tuple, is an owned value or a struct declared 'owned' and not 'readonly'. Remove the tier, or use 'readonly ref' or 'ref' for an alias of a storage location. Where the type is a Mist class or struct that can be declared owned -- not an abstract type, an array, a .NET type, a newtype, a relevant type or one derived from a .NET class -- declare it 'owned' when its values must have one owner; where it is a type parameter, constrain it 'owned', 'affine' or 'linear'.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("tier", SlotKind.Enum), new Slot("type", SlotKind.Type), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic ParameterNeedsTier = new(
        DiagnosticNumber.Mint("MIST0555"),
        Title: "Owned value parameter needs a tier",
        Template: "Parameter '{parameter}' of '{member}' has the owned value type '{type}' but {written}. Write one of {tiers}.",
        Description: "A parameter of an owned value type must say what the call does with the caller's value: take it, lend it, or lend a view of it. With no tier, or with a bare 'ref' or a 'ref' that names a specifier, the parameter would be a shared reference to an owned value. Write the tier the callee needs.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("written", SlotKind.Enum), new Slot("tiers", SlotKind.Name)]);

    public static readonly MistDiagnostic ResultNotOwned = new(
        DiagnosticNumber.Mint("MIST0556"),
        Title: "Owned value result not owned",
        Template: "'{member}' returns the owned value type '{type}' without 'owned'. A result of an owned value type is handed to its caller as its one owner; {remedy}.",
        Description: "A member that returns a value of an owned value type hands its caller the one owner of that value, so the result must be declared 'owned'. A result with no tier would be a shared reference to an owned value, and a 'borrowed' or 'frozen' result would lend a value nothing keeps. Declare the result 'owned'.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic NoTierPosition = new(
        DiagnosticNumber.Mint("MIST0557"),
        Title: "Owned value with no tier position",
        Template: "{kind} '{member}' takes or gives the owned value type '{type}', and it has no position for a tier. Only a method, constructor or cast can give an owned value, and only a method, constructor, operator or cast can take one.",
        Description: "A property, an indexer, a local function's result, a lambda's parameter and an operator's result have nowhere to write a tier, so nothing could say whether the owned value is taken, lent or handed over. They cannot take or give an owned value. Use a method or cast with a tiered parameter or an 'owned' result instead.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic LeaseField = new(
        DiagnosticNumber.Mint("MIST0558"),
        Title: "Lease tier on field",
        Template: "Field '{field}' is written '{tier}'; a field is never a lease. Remove '{tier}': {reason}.",
        Description: "A 'borrowed' or 'frozen' tier is a lease: a binding or parameter that refers to a value another place owns, for as long as a call or a block runs. A field outlives any such lease, so it cannot hold one. Remove the tier; an instance field of an owned type is owned without the keyword, and a static field or a field of an ordinary type takes no tier.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("tier", SlotKind.Enum), new Slot("reason", SlotKind.Text)]);

    public static readonly MistDiagnostic RefReturnOfOwnedValue = new(
        DiagnosticNumber.Mint("MIST0585"),
        Title: "Ref return of an owned value",
        Template: "'{member}' cannot return '{type}' by reference: it would alias a location holding an owned value. Return it 'owned' instead, leaving its location filled. {remedy}",
        Description: "A 'ref' or 'readonly ref' result aliases a storage location, and a location holding an owned value is an owning slot: an alias to it carries no tier, so its caller could move the value out, or hold it while the owner replaces it. A 'ref' parameter of an owned value is refused for the same reason. Return the value 'owned', taken out of its location by an exchange or copied where its type has a 'Clone()', or lend the location through a 'borrowed ref' parameter.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic SlotReceiverLevel = new(
        DiagnosticNumber.Mint("MIST0695"),
        Title: "Slot filler requires stronger access",
        Template: "'{type}' does not fill slot '{slot}' of '{abstractType}': its '{member}' requires {required} access to 'this', and the slot guarantees {available} access.",
        Description: "A caller that reaches a value through an abstract type calls a slot at the level the slot states: the level its 'with' clause writes, 'readonly ref' for a slot that writes 'readonly', 'local readonly' or 'pure', and 'borrowed' otherwise. The member that fills the slot must be callable at that level, or a lease could move or change the value it only borrows. Lower what the member does with 'this', or remove the slot's 'with readonly ref' or readonly promise where its fillers need 'borrowed'. No slot grants 'owned', so a member that consumes its receiver fills none.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("slot", SlotKind.Name), new Slot("abstractType", SlotKind.Type), new Slot("member", SlotKind.Name),
            new Slot("required", SlotKind.Enum), new Slot("available", SlotKind.Enum)],
        Related: [DiagnosticNumber.Mint("MIST0544")]);

    public static readonly MistDiagnostic DuplicateMemberName = new(
        DiagnosticNumber.Mint("MIST0722"),
        Title: "Duplicate member name",
        Template: "Type '{type}' already declares a member named '{member}'. Only methods share a name, and only with other methods.",
        Description: "A field, a property, a method or a nested type has the name of another member of the same type. One name can stand for several methods, which their parameters tell apart, but a field, a property or a nested type shares its name with no member of another kind. Rename one of the two.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("member", SlotKind.Name)]);

    public static readonly MistDiagnostic ParameterNamedLikeTypeParameter = new(
        DiagnosticNumber.Mint("MIST0723"),
        Title: "Parameter named like a type parameter",
        Template: "Parameter '{parameter}' has the name of a type parameter of '{method}'.",
        Description: "A generic method declares its type parameters and its parameters in one scope, where a name is declared once, so a parameter, or the name a 'with' clause gives a context value, cannot repeat the name of one of the method's own type parameters. Rename one of the two. A type parameter of the enclosing type belongs to another scope, and a parameter can repeat its name.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("method", SlotKind.Name)]);
}