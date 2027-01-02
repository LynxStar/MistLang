namespace Mist.ProgramModel.Model.Expressions;

internal enum AsConversionKind : byte
{
    Identity,
    Widening,
    Narrowing,
    UnionExtraction
}