namespace Mist.ProgramModel.Model.Enums;

/// <summary>
/// How a .NET member reads the object passed for a parameter, when it is certain to do nothing else with it.
/// </summary>
internal enum ArgumentReading
{
    Unknown,
    Elements,
    Text,
}