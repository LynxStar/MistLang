namespace Mist.ProgramAnalysis.Ownership;

internal enum StandsAs
{
    Nothing,

    Copy,

    Temporary,

    Places,
}