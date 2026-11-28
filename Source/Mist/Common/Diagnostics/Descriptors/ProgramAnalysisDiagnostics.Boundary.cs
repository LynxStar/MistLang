#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic ClrMemberOnOwnedValue = new(
        DiagnosticNumber.Mint("MIST0596"),
        Title: "Foreign member on an owned value",
        Template: "Cannot call .NET member '{member}' on {value}, an owned value of type '{type}': .NET code may keep the object it runs on, and lending it proves nothing to .NET. {remedy}",
        Description: "An owned value has exactly one holder, and Mist can prove nothing about what .NET code does with an object it is given. A receiver cannot be moved without destroying the object, so no .NET-declared member may run on an owned value: a method, a property, an indexer, 'ToString' and 'GetHashCode' included, and the 'ToString' or 'TryFormat' that string interpolation or concatenation calls unless a Mist member that reads 'this' answers it in a .NET slot, such as one of 'IFormattable'. A Mist 'ToString()' that fills no .NET slot is not what .NET formatting calls. Declare the member on the owned type, or on an abstract type a type parameter is constrained to, read the fields you need, or format a value that is not owned.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("value", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("remedy", SlotKind.Text)]);

    public static readonly MistDiagnostic ClrResultUnproven = new(
        DiagnosticNumber.Mint("MIST0597"),
        Title: "Foreign result of an owned type",
        Template: "Cannot take the result of .NET member '{member}', a value of type '{type}' that is or holds an owned value: nothing proves .NET code keeps no other reference to it, so it cannot be owned.",
        Description: "An owned value has exactly one holder from its creation. A value a .NET-declared method, constructor, conversion, property, indexer, field or 'out' parameter gives back may still be held by .NET code, so its owned type would promise a uniqueness nothing proves. The same holds for a value of a type holding owned values, such as an array or a .NET collection of them, that a generic .NET method gives back. The one exception is a task .NET creates for each call: a 'ValueTask' whose result holds no owned value. Create owned values in Mist, or have .NET return a value that is not owned.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic ObligationPassedToClr = new(
        DiagnosticNumber.Mint("MIST0598"),
        Title: "Obligation passed to foreign code",
        Template: "Cannot pass {value} of {discipline} type '{type}' to parameter '{parameter}' of .NET member '{member}': an owned value passed to .NET is moved there, and .NET code never drops a value, so the obligation would be lost.",
        Description: "Passing an owned value to a parameter a .NET member declares moves it into .NET, which keeps or discards it as it likes. A linear or relevant value must be dropped or consumed in Mist exactly as its discipline says, so it cannot be handed to .NET at all: a union or optional holding one, and a 'ValueTask', included. Consume the value in Mist and pass .NET what it needs from it.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("value", SlotKind.Name), new Slot("discipline", SlotKind.Enum), new Slot("type", SlotKind.Type), new Slot("parameter", SlotKind.Name), new Slot("member", SlotKind.Name)]);

    public static readonly MistDiagnostic ClrCallbackTier = new(
        DiagnosticNumber.Mint("MIST0599"),
        Title: "Foreign callback takes an owned tier",
        Template: "'{member}' answers .NET slot '{slot}', which .NET code calls with references it keeps: {reason}.",
        Description: "A Mist member that fills a slot a .NET type declares is called by .NET code, which passes only references it holds and proves no tier. So such a member may not take 'this' owned, may not take an owned value 'owned' or 'borrowed ref', and may not take an owned value 'borrowed' beside another owned value, since .NET may pass one object in both places. Read what the member needs at 'frozen' or 'readonly ref', or keep the operation a Mist member that .NET does not call.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("slot", SlotKind.Name), new Slot("reason", SlotKind.Name)]);
}