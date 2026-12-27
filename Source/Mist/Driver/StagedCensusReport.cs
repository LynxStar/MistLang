using System.Globalization;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Waits;

namespace Mist.Driver;

internal static class StagedCensusReport
{
    public static void Write(string path, StagedCensus census, AnalyzedProgram program)
    {
        using var output = new StreamWriter(path);
        output.WriteLine("kind\ttype\tmember\torigin\tstatements\toutcome\tdetails...");
        output.WriteLine($"waits\t\t\t\t\t{program.Waiting.Count.ToString(CultureInfo.InvariantCulture)}");
        foreach(var row in census.Rows.OrderBy(row => row.Kind, StringComparer.Ordinal)
            .ThenBy(row => row.Type, StringComparer.Ordinal).ThenBy(row => row.Member, StringComparer.Ordinal))
        {
            string[] cells = [row.Kind, row.Type, row.Member, row.Origin, row.Statements?.ToString(CultureInfo.InvariantCulture) ?? "", row.Outcome, .. row.Details];
            output.WriteLine(string.Join('\t', cells.Select(Cell)));
        }
    }

    private static string Cell(string cell)
    {
        return cell.Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }
}