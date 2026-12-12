using global::Standard;

int[] numbers = new int[] { 10, 20, 30, 40, 50 };
global::System.Index fromEnd = ^2;
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"valueAtStored={numbers[fromEnd]}"));
global::System.Range window = 0..2;
int[] slice = numbers[window];
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"slice0={slice[0]}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"slice1={slice[1]}"));
