namespace Mist.ProgramAnalysis.Content;

internal enum ValueConversion
{
    Number,
    Storage,
    Delegate,
    Clone,
    Tuple,
    Absent,
    MapPresent,
    MapUnion,
    Retype,
    Widen,
    Upcast,
    Present,
    Enter,
    Spread,
    EnumValue,
    EnumCopy,
    UnitType,
}