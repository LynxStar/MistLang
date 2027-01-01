using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal static class EnumFacts
{
    public static EnumDefinition Definition(EnumType type, IMistType? owner = null)
    {
        return EnumSemantics.Definition(type, owner);
    }

    public static IMistType? Payload(IMistType type)
    {
        return EnumSemantics.Payload(type);
    }

    public static EnumComparison? Compare(IMistType left, IMistType right, BinaryOperatorKind kind, ComparisonPattern? pattern = null)
    {
        return EnumSemantics.Compare(left, right, kind, pattern);
    }

    public static bool TestsBox(IMistType source, IMistType target)
    {
        return EnumSemantics.TestsBox(source, target);
    }

    public static EnumMember? Default(IMistType type)
    {
        return EnumSemantics.Default(type);
    }

    public static EnumLookup Lookup(EnumType type, IMistType parameter)
    {
        return EnumSemantics.Lookup(type, parameter);
    }

    public static object? Mask(EnumType type)
    {
        return EnumSemantics.Mask(type, type.UnderlyingType!);
    }

    public static IReadOnlyList<EnumMember>? Round(IMistType type)
    {
        return EnumSemantics.Round(type);
    }
}