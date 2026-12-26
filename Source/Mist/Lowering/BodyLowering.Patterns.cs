using Mist.ProgramModel.Model.Expressions;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    private Operation LowerIsPattern(IsPatternExpression test)
    {
        return new Copy(test, Refused("pattern: is", test.Type, test));
    }

    private Operation LowerSwitch(SwitchExpression selection)
    {
        return new Copy(selection, Refused("pattern: switch", selection.Type, selection));
    }
}