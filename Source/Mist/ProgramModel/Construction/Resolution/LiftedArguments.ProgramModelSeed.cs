using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface ILiftedArgumentEntities : IArgumentTypes
{
    IMistType LiftSigned(long value);
    IMistType LiftUnsigned(ulong value);
    IMistType LiftBoolean(bool value);
    IMistType LiftCharacter(string lexeme);
    IMistType LiftPack(IReadOnlyList<IMistType> elements);
    void RefuseRange(TypeArgumentNode written, string spelling, bool isSigned);
}

internal static class LiftedArguments
{
    public static IMistType? Lift(TypeArgumentNode written, ILiftedArgumentEntities entities)
    {
        return written switch
        {
            IntegerLiteralTypeArgumentTypeArgumentNode integer => Integer(written, integer.Literal.Lexeme, entities),
            NegatedIntegerTypeArgumentTypeArgumentNode negated => Negated(written, negated.Literal.Lexeme, entities),
            HexLiteralTypeArgumentTypeArgumentNode hex => Integer(written, hex.Literal.Lexeme, entities),
            BinaryLiteralTypeArgumentTypeArgumentNode binary => Integer(written, binary.Literal.Lexeme, entities),
            TrueLiteralTypeArgumentTypeArgumentNode => entities.LiftBoolean(true),
            FalseLiteralTypeArgumentTypeArgumentNode => entities.LiftBoolean(false),
            CharLiteralTypeArgumentTypeArgumentNode character => entities.LiftCharacter(character.Literal.Lexeme),
            BracketedPackTypeArgumentTypeArgumentNode bracketed => Pack(bracketed, entities),
            _ => null,
        };
    }

    private static IMistType Integer(TypeArgumentNode written, string lexeme, ILiftedArgumentEntities entities)
    {
        switch(Magnitude(lexeme))
        {
            case { } magnitude and <= long.MaxValue:
                return entities.LiftSigned((long)magnitude);

            case { } magnitude:
                return entities.LiftUnsigned(magnitude);

            default:
                entities.RefuseRange(written, lexeme, isSigned: false);
                return entities.Failure;
        }
    }

    private static IMistType Negated(TypeArgumentNode written, string lexeme, ILiftedArgumentEntities entities)
    {
        switch(Magnitude(lexeme))
        {
            case { } magnitude and <= long.MaxValue:
                return entities.LiftSigned(-(long)magnitude);

            case 9223372036854775808UL:
                return entities.LiftSigned(long.MinValue);

            default:
                entities.RefuseRange(written, $"-{lexeme}", isSigned: true);
                return entities.Failure;
        }
    }

    private static ulong? Magnitude(string lexeme)
    {
        return IntegerLiteralValues.Read(lexeme) switch
        {
            int small => (ulong)small,
            uint unsigned => unsigned,
            long wide => (ulong)wide,
            ulong widest => widest,
            _ => null,
        };
    }

    private static IMistType Pack(BracketedPackTypeArgumentTypeArgumentNode bracketed, ILiftedArgumentEntities entities)
    {
        var elements = new List<IMistType>();
        if(bracketed.PackElements is { } written)
        {
            elements.Add(entities.Resolve(written.TypeReference));
            foreach(var element in written.TypeReferences)
            {
                elements.Add(entities.Resolve(element));
            }
        }

        return entities.LiftPack(elements);
    }
}