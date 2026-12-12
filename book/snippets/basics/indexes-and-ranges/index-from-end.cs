using global::Standard;

int[] numbers = new int[] { 10, 20, 30, 40, 50 };
int last = numbers[^1];
int secondToLast = numbers[^2];
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"last={last}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"secondToLast={secondToLast}"));
