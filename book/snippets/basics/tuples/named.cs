using global::Standard;

(int x, int y) point = (x: 3, y: 4);
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"point.x={point.x} point.y={point.y}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"positional: Item1={point.Item1} Item2={point.Item2}"));
