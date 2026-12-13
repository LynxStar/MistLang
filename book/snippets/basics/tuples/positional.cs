using global::Standard;

(int, string) pair = (42, "forty-two");
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"pair.Item1={pair.Item1} pair.Item2={pair.Item2}"));
