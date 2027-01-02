namespace Mist.ProgramModel.Construction;

internal static class CharacterLiterals
{
    internal static char Decode(string lexeme)
    {
        return CharacterLiteralValues.Decode(lexeme) ?? throw new FormatException($"Invalid character literal: {lexeme}");
    }
}