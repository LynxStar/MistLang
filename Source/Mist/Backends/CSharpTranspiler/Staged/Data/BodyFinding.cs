using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal enum BodyRule
{
    DefinedBeforeUse = 1,
    SettledOperands = 2,
    ReleasedExactlyOnce = 3,
    NoOpenType = 4,
    StructuredExits = 5,
}

internal sealed record BodyFinding(BodyRule Rule, string Detail)
{
    public override string ToString()
    {
        var title = Rule switch
        {
            BodyRule.DefinedBeforeUse => "defined before use",
            BodyRule.SettledOperands => "settled operands",
            BodyRule.ReleasedExactlyOnce => "released exactly once",
            BodyRule.NoOpenType => "no open type",
            _ => "structured exits",
        };

        return $"rule {(int)Rule} ({title}): {Detail}";
    }
}

internal sealed class BodyCheckException(string body, IReadOnlyList<BodyFinding> findings)
    : InvalidOperationException($"Lowered body {body} breaks {string.Join("; ", findings)}")
{
    public string Body { get; } = body;

    public IReadOnlyList<BodyFinding> Findings { get; } = findings;
}