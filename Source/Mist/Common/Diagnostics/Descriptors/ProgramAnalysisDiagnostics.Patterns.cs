#pragma warning disable IDE0130
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static partial class ProgramAnalysisDiagnostics
{
    public static readonly MistDiagnostic OwnedMemberBoundByPattern = new(
        DiagnosticNumber.Mint("MIST0591"),
        Title: "Owned member bound by a pattern",
        Template: "This pattern binds '{name}', an owned value inside the tested value{scrutinee? '{scrutinee}'}; a pattern lends only the whole value. {remedy}",
        Description: "A type pattern lends the value it tests, as a whole. A property, positional or 'var' subpattern that names an owned member would hold that member apart from its parent, and lending a member apart from its parent is not part of the language. Bind the whole value and reach the member through it, or take the member out of its slot with ':=' or '=:'.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("name", SlotKind.Name), new Slot("scrutinee", SlotKind.Optional, SlotKind.Name), new Slot("remedy", SlotKind.Text)],
        Related: [DiagnosticNumber.Mint("MIST0584")]);

    public static readonly MistDiagnostic MovingPatternSourceNotOwner = new(
        DiagnosticNumber.Mint("MIST0592"),
        Title: "Moving pattern source not an owner",
        Template: "'is owned' moves only an owned local, an owned parameter or a temporary; the tested value{scrutinee? '{scrutinee}'} is {kind}.",
        Description: "A moving type pattern 'x is owned T name' moves the tested value into 'name' on a match, so the value must be one this body owns outright: an owned local, an owned parameter, or a temporary nothing else holds. A lease, 'this', a context binding or a selection between values reaches a value its holder keeps, and a field leaves its object only by an exchange, except in its type's own 'Drop()', which consumes the whole object and so may move a field with 'is owned' too. Test without 'owned' to lend the value instead, or, where its type has a 'Clone()', clone it and move the clone.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("scrutinee", SlotKind.Optional, SlotKind.Name), new Slot("kind", SlotKind.Enum)],
        Related: [DiagnosticNumber.Mint("MIST0584")]);

    public static readonly MistDiagnostic GuardEndsTestedValue = new(
        DiagnosticNumber.Mint("MIST0593"),
        Title: "Guard ends a tested value",
        Template: "This guard would {action} '{place}' while a later arm still tests it, so that arm would bind a value that has ended. Make the change outside the switch.",
        Description: "A switch tests its arms in order, and a guard runs before the arms after it. A guard that moves, changes, exchanges or lends the slot of the tested value or of what its arm's 'is owned' or temporary binding owns, borrows an object that holds the tested value, or calls a member that writes the field holding it, may end that value on the path where the guard fails, and a later arm would then test or bind a value that no longer exists. Make the change in the arm's result, or outside the switch.",
        Category: DiagnosticCategory.Own,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("action", SlotKind.Enum), new Slot("place", SlotKind.Name)],
        Related: [DiagnosticNumber.Mint("MIST0227")]);
}