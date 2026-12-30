using System.Text.Json;
using Mist.Driver;

namespace Mist.Tests.Driver;

internal static class RestoreFixture
{
    public static DotnetOutcome Assets(string directory, object? framework = null, string? packages = null)
    {
        var assets = new
        {
            targets = new Dictionary<string, object>
            {
                ["net10.0"] = new Dictionary<string, object>
                {
                    ["Newtonsoft.Json/13.0.3"] = new
                    {
                        compile = new Dictionary<string, object> { ["lib/net6.0/Newtonsoft.Json.dll"] = new { } },
                    },
                },
            },
            packageFolders = new Dictionary<string, object> { [packages ?? directory] = new { } },
            project = new { frameworks = new Dictionary<string, object> { ["net10.0"] = framework ?? new { } } },
        };

        var obj = Directory.CreateDirectory(Path.Combine(directory, "obj"));
        File.WriteAllText(Path.Combine(obj.FullName, "project.assets.json"), JsonSerializer.Serialize(assets));
        return new DotnetOutcome(0, "", "", TimedOut: false);
    }
}