using global::Standard;

global::System.Text.RegularExpressions.Regex digits = new global::System.Text.RegularExpressions.Regex("\\d+", global::System.Text.RegularExpressions.RegexOptions.Compiled | global::System.Text.RegularExpressions.RegexOptions.CultureInvariant);
global::System.Console.WriteLine($"pattern={digits.ToString()}");
global::System.Console.WriteLine($"matches_123={digits.IsMatch("123")}");
global::System.Console.WriteLine($"matches_abc={digits.IsMatch("abc")}");
