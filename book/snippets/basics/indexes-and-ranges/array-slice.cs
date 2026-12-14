using global::Standard;

int[] numbers = new int[] { 10, 20, 30, 40, 50 };
int[] slice = numbers[1..4];
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"length={slice.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"first={slice[0]}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"last={slice[^1]}"));
slice[0] = 999;
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"sliceMutated={slice[0]}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"sourceUnchanged={numbers[1]}"));
