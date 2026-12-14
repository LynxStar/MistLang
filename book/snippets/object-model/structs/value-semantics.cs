using global::Standard;

global::Snippet.Color a = new global::Snippet.Color(255, 0, 0);
global::Snippet.Color b = a;
b.r = 0;
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"a.r={a.r} b.r={b.r}"));
global::Snippet.Point p1 = new global::Snippet.Point(3, 4);
global::Snippet.Point p2 = p1;
