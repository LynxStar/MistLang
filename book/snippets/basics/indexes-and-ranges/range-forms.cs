using global::Standard;

int[] numbers = new int[] { 10, 20, 30, 40, 50 };
int[] both = numbers[1..4];
int[] startOnly = numbers[2..];
int[] endOnly = numbers[..2];
int[] full = numbers[..];
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"both={both.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"startOnly={startOnly.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"endOnly={endOnly.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"full={full.Length}"));
