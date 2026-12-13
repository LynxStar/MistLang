using global::Standard;

global::System.Text.RegularExpressions.Regex wordPattern = new global::System.Text.RegularExpressions.Regex("\\bcat\\b", global::System.Text.RegularExpressions.RegexOptions.Compiled | global::System.Text.RegularExpressions.RegexOptions.CultureInvariant);
global::System.Console.WriteLine($"cat_in_the_cat_sat={wordPattern.IsMatch("the cat sat")}");
global::System.Console.WriteLine($"cat_in_concatenate={wordPattern.IsMatch("concatenate")}");
global::System.Console.WriteLine($"cat_in_cat={wordPattern.IsMatch("cat")}");
