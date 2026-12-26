using Mist.ProgramModel.Model.Members;

namespace Mist.Lowering;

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

/// <summary>
/// A finding is a defect of the lowering, never of the program, so it is not an <see cref="UnsupportedConstructException"/>:
/// that one names a construct the user may avoid, and the driver reports it as such.
/// </summary>
internal static class BodyCheck
{
    public static LoweredBody Lower(BodyRequest request)
    {
        var body = BodyLowering.Lower(request);
        Require(request, body);
        return body;
    }

    public static void Require(BodyRequest request, LoweredBody body)
    {
        var findings = Findings(request, body);
        if(findings.Count > 0)
        {
            throw new BodyCheckException(Name(request.Method), findings);
        }
    }

    public static IReadOnlyList<BodyFinding> Findings(BodyRequest request, LoweredBody body)
    {
        var findings = new List<BodyFinding>();
        var seen = new HashSet<BodyFinding>();
        void report(BodyRule rule, string detail)
        {
            var finding = new BodyFinding(rule, detail);
            if(seen.Add(finding))
            {
                findings.Add(finding);
            }
        }

        new BodyShape(request, report).Check(body);
        if(!findings.Exists(finding => finding.Rule == BodyRule.StructuredExits))
        {
            new BodyPaths(request, body, report).Check();
        }

        return findings;
    }

    private static string Name(Method method)
    {
        var parameters = string.Join(", ", method.ParametersList.Select(parameter => parameter.Type.Name));
        return $"{method.DeclaringType?.FullyQualifiedName ?? "?"}.{method.Name}({parameters})";
    }
}