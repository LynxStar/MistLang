using global::Standard;

int i = 42;
string interp = global::System.FormattableString.Invariant($"The answer is {i}");
string interpExpr = global::System.FormattableString.Invariant($"Doubled: {i * 2}");
global::System.Console.WriteLine(interp);
global::System.Console.WriteLine(interpExpr);
