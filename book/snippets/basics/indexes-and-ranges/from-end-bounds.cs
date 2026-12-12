using global::Standard;

int[] numbers = new int[] { 10, 20, 30, 40, 50 };
int[] trimmed = numbers[1..^1];
int[] lastThree = numbers[^3..];
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"trimmed={trimmed.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"trimmedFirst={trimmed[0]}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"lastThree={lastThree.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"lastThreeFirst={lastThree[0]}"));
