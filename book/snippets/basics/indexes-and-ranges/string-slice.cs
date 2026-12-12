using global::Standard;

string text = "Hello, world";
string hello = text[0..5];
string world = text[7..];
global::System.Console.WriteLine($"hello={hello}");
global::System.Console.WriteLine($"world={world}");
global::System.Console.WriteLine($"last={text[^1]}");
