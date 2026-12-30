using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class RegexConversionTypes
{
    public HandBuiltModel Model { get; }

    public ClassType Regex { get; }
    public ClassType String { get; }
    public ClassType Label { get; } = HandBuiltModel.Class("Label");
    public ClassType Meters { get; } = HandBuiltModel.Class("Meters");
    public ClassType Feet { get; } = HandBuiltModel.Class("Feet");
    public ClassType Level { get; } = HandBuiltModel.Class("Level");
    public ClassType Grade { get; } = HandBuiltModel.Class("Grade");
    public ClassType Pattern { get; } = HandBuiltModel.Class("Pattern");
    public EnumType Priority { get; }

    public CastOperator RegexToString { get; }
    public CastOperator StringToLabel { get; }
    public CastOperator StringToMeters { get; }
    public CastOperator MetersToFeet { get; }
    public CastOperator IntToLevel { get; }
    public CastOperator LevelToGrade { get; }
    public CastOperator PatternToRegex { get; }

    public RegexConversionTypes(HandBuiltModel model, EnumType priority)
    {
        Model = model;
        Regex = model.Type("Regex");
        String = model.Type("String");
        Priority = priority;
        RegexToString = HandBuiltModel.Conversion(Regex, Regex, String, isIntrinsic: true);
        StringToLabel = HandBuiltModel.Conversion(Label, String, Label);
        StringToMeters = HandBuiltModel.Conversion(Meters, String, Meters);
        MetersToFeet = HandBuiltModel.Conversion(Feet, Meters, Feet, isImplicit: false);
        _ = HandBuiltModel.Conversion(Feet, model.Type("Int32"), Feet, isImplicit: false);
        IntToLevel = HandBuiltModel.Conversion(Level, model.Type("Int32"), Level);
        LevelToGrade = HandBuiltModel.Conversion(Grade, Level, Grade, isImplicit: false);
        PatternToRegex = HandBuiltModel.Conversion(Pattern, Pattern, Regex);
    }
}