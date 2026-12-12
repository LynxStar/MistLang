using global::Standard;

global::System.Text.RegularExpressions.Regex letters = new global::System.Text.RegularExpressions.Regex("[a-zA-Z]+", global::System.Text.RegularExpressions.RegexOptions.Compiled | global::System.Text.RegularExpressions.RegexOptions.CultureInvariant);
global::System.Console.WriteLine($"pattern={letters.ToString()}");
global::System.Console.WriteLine($"matches_Hello={letters.IsMatch("Hello")}");
global::System.Console.WriteLine($"matches_123={letters.IsMatch("123")}");
