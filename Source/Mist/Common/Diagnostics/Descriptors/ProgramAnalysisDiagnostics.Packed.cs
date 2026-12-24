#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic PackedGroupOutsideStruct = new(
        DiagnosticNumber.Mint("MIST0732"),
        Title: "Packed group outside a struct",
        Template: "A packed group belongs in a struct, and '{type}' is a class.",
        Description: "A packed group keeps several small fields of a struct in one whole number. This version builds it for structs only. Move the group into a struct and hold that struct in a field of the class.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic PackedGroupInReadonlyStruct = new(
        DiagnosticNumber.Mint("MIST0733"),
        Title: "Packed group in a readonly struct",
        Template: "A packed group cannot be in readonly struct '{type}'. A packed field is written by storing its whole group, and a readonly struct stores nothing after it is made.",
        Description: "Every field of a readonly struct is assigned in a constructor and never again. A packed field has no storage of its own: writing one reads the group's number, changes its bits and stores the number. This version does not build that for a readonly struct. Declare the struct without 'readonly', or keep the fields outside a packed group.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic PackedStorageNotWholeNumber = new(
        DiagnosticNumber.Mint("MIST0734"),
        Title: "Packed storage not a whole number",
        Template: "'{type}' cannot hold a packed group. Its storage is one of byte, sbyte, ushort, short, uint, int, ulong or long.",
        Description: "The type in the parentheses of 'packed(...)' is the whole number that holds the group's fields, and its size is the size of the group. Only the eight whole number types can be that storage.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic PackedFieldModifier = new(
        DiagnosticNumber.Mint("MIST0735"),
        Title: "Modifier on a packed field",
        Template: "Packed field '{field}' cannot be '{modifier}'. A packed field takes 'public', 'private', 'protected' or 'internal' and no other modifier.",
        Description: "A packed field is part of each value of its struct and shares its storage with the other fields of its group. It cannot be static, it cannot be readonly because writing it stores the whole group, and it holds a number, which has no ownership. Remove the modifier, or declare the field outside the packed group.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("modifier", SlotKind.Text)]);

    public static readonly MistDiagnostic PackedFieldNoFixedWidth = new(
        DiagnosticNumber.Mint("MIST0736"),
        Title: "Packed field has no fixed width",
        Template: "Packed field '{field}' has type '{type}', which has no fixed number of bits. A packed field is a bool, a whole number, a whole number with a range, or an enum of whole numbers declared in Mist.",
        Description: "A packed field takes a fixed number of bits of its group's storage, so its type must have a known, finite set of whole number values: 'bool', one of the eight whole number types, a refinement of one whose range the compiler can read, or an enum declared in Mist whose members are whole numbers. Text, floating-point numbers, 'char', structs, tuples, arrays, optionals, type parameters and .NET enums are declared outside the group.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic PackedWidthNotWritten = new(
        DiagnosticNumber.Mint("MIST0737"),
        Title: "Packed field width not written",
        Template: "Packed field '{field}' has type '{type}', which needs {needed} bits today and may grow. Write its width: '{example}'.",
        Description: "The values of a range or of an enum can change when its declaration changes. If the width of a packed field followed them, every field after it would move without a message, and a number stored earlier would read as different values. So a packed field of a range or of an enum writes its width after its name. When the type later needs more bits, the compiler stops at this field and nothing moves.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("needed", SlotKind.Quantity), new Slot("example", SlotKind.Text)]);

    public static readonly MistDiagnostic PackedWidthTooSmall = new(
        DiagnosticNumber.Mint("MIST0738"),
        Title: "Packed field width too small",
        Template: "Packed field '{field}' is written as {written} bits and its type '{type}' needs {needed}.",
        Description: "A packed field's width must hold every value of its type. A width never narrows a type: to keep fewer values, give the field a range, such as 'int >= 0 and < 16', which needs 4 bits. If the type has grown, as when an enum gains members, widen the field and check every number stored with the earlier layout.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("written", SlotKind.Quantity), new Slot("type", SlotKind.Type), new Slot("needed", SlotKind.Quantity)]);

    public static readonly MistDiagnostic PackedWidthOutOfRange = new(
        DiagnosticNumber.Mint("MIST0739"),
        Title: "Packed width out of range",
        Template: "The number of bits of {entry} must be a whole number from 1 to 64.",
        Description: "A packed field's written width and the count of a 'reserved' entry are numbers of bits. The largest storage a packed group can have is 64 bits, and an entry takes at least one.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("entry", SlotKind.Text)]);

    public static readonly MistDiagnostic PackedGroupDoesNotFit = new(
        DiagnosticNumber.Mint("MIST0740"),
        Title: "Packed group does not fit",
        Template: "This packed group needs {needed} bits and '{storage}' has {available}. {entry} would take bits {first} to {last}.",
        Description: "The entries of a packed group take the bits of its storage in the order written, the first from bit 0. Together they need more bits than the storage type has. Choose a larger storage type, narrow a field's type, or move a field out of the group.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots:
        [
            new Slot("needed", SlotKind.Quantity), new Slot("storage", SlotKind.Type), new Slot("available", SlotKind.Quantity),
            new Slot("entry", SlotKind.Text), new Slot("first", SlotKind.Quantity), new Slot("last", SlotKind.Quantity),
        ]);

    public static readonly MistDiagnostic PackedFieldNoDefault = new(
        DiagnosticNumber.Mint("MIST0741"),
        Title: "Packed field has no default",
        Template: "Packed field '{field}' has no default: its type '{type}' {reason}. Give it an initializer, such as '{example}'.",
        Description: "Every packed field has a default, so that new storage always holds a value of every field: in 'new T()', in each element of 'new T[n]' and in a field that has no initializer. A field without an initializer starts as false, as 0, or as the member its enum marks 'default'. This field's type has none of these. A constructor that assigns the field does not lift the error, since an array element is made without one.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("reason", SlotKind.Text), new Slot("example", SlotKind.Text)]);

    public static readonly MistDiagnostic PackedInitializerNotConstant = new(
        DiagnosticNumber.Mint("MIST0742"),
        Title: "Packed field initializer not constant",
        Template: "The initializer of packed field '{field}' must be a literal, a negated literal or an enum member.",
        Description: "A packed field's default is part of how its group is stored, so the compiler must know it: 'true', a number such as 3 or -1, or a member of the field's enum. Assign a computed value in a constructor instead, and give the field a constant default.",
        Category: DiagnosticCategory.Dec,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name)]);

    public static readonly MistDiagnostic PackedNumberNotStorage = new(
        DiagnosticNumber.Mint("MIST0743"),
        Title: "Number is not the group's storage",
        Template: "Cannot cast '{source}' to '{target}'. '{target}' is one packed group, so a cast to it takes a number of its storage type '{storage}', and '{source}' does not convert to '{storage}' implicitly. Cast the number to '{storage}' first.",
        Description: "A struct that stores nothing but one packed group converts from a number of the group's storage type, and the result is absent when the number is not a value of the struct. A number of a wider type could lose bits on the way, so it is not taken. Cast the number to the storage type first, which says that the upper bits are not wanted.",
        Category: DiagnosticCategory.Typ,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("source", SlotKind.Type), new Slot("target", SlotKind.Type), new Slot("storage", SlotKind.Type)]);
}