using global::Standard;

global::System.Span<int> buffer = stackalloc int[5];
buffer[0] = 10;
buffer[1] = 20;
buffer[2] = 30;
buffer[3] = 40;
buffer[4] = 50;
global::System.Span<int> view = buffer[1..4];
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"viewLength={view.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"view0={view[0]}"));
view[0] = 99;
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"buffer1={buffer[1]}"));
