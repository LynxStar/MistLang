using System.Collections.Immutable;

namespace Mist.Backends.CSharpTranspiler;

internal static class RuntimeConfigEmitter
{
    public static string Emit(ImmutableArray<string> sharedFrameworks, Version runtimeVersion)
    {
        var majorMinor = runtimeVersion.ToString(2);
        var version = $"{majorMinor}.0";
        if(sharedFrameworks.Length == 1)
        {
            return $$"""
                {
                  "runtimeOptions": {
                    "tfm": "net{{majorMinor}}",
                    "framework": {
                      "name": "{{sharedFrameworks[0]}}",
                      "version": "{{version}}"
                    }
                  }
                }
                """;
        }

        var frameworks = string.Join(",\n", sharedFrameworks.Select(name => $$"""
                  {
                    "name": "{{name}}",
                    "version": "{{version}}"
                  }
            """));
        return $$"""
            {
              "runtimeOptions": {
                "tfm": "net{{majorMinor}}",
                "frameworks": [
            {{frameworks}}
                ]
              }
            }
            """;
    }
}