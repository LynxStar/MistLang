using global::Standard;

global::System.Text.RegularExpressions.Regex fullDigits = new global::System.Text.RegularExpressions.Regex("\\d{3}", global::System.Text.RegularExpressions.RegexOptions.Compiled | global::System.Text.RegularExpressions.RegexOptions.CultureInvariant);
global::System.Console.WriteLine($"fullmatch_123={(global::System.Text.RegularExpressions.Regex.IsMatch("123", "\\A(?:" + fullDigits.ToString() + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant))}");
global::System.Console.WriteLine($"fullmatch_1234={(global::System.Text.RegularExpressions.Regex.IsMatch("1234", "\\A(?:" + fullDigits.ToString() + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant))}");
global::System.Console.WriteLine($"fullmatch_12={(global::System.Text.RegularExpressions.Regex.IsMatch("12", "\\A(?:" + fullDigits.ToString() + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant))}");
global::System.Console.WriteLine($"fullmatch_abc={(global::System.Text.RegularExpressions.Regex.IsMatch("abc", "\\A(?:" + fullDigits.ToString() + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant))}");
