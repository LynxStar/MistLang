using global::Standard;

Union_String_String_Seat_X0B8611B3 ReadSeat(object input)
{
    return input switch { string and var __e1 and var seat when global::System.Text.RegularExpressions.Regex.IsMatch(__e1, "\\A(?:" + "[A-Z][1-9]" + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant) => global::Union_String_String_Seat_X0B8611B3.FromString_Seat_X0B8611B3(seat), var _ => global::Union_String_String_Seat_X0B8611B3.FromString("Expected a seat such as A7") };
}
global::Snippet.Record_2<string, int> selected = new global::Snippet.Record_2<string, int>(("A", 7));
string selectedLabel = selected.Map<string>((string row, int number) => global::System.FormattableString.Invariant($"{row}{number}"));
global::System.Console.WriteLine((ReadSeat(selectedLabel)).Payload);
global::Snippet.Record_3<string, int, int> adjacent = new global::Snippet.Record_3<string, int, int>(("A", 7, 1));
string adjacentLabel = adjacent.Map<string>((string row, int number, int offset) => global::System.FormattableString.Invariant($"{row}{number + offset}"));
global::System.Console.WriteLine((ReadSeat(adjacentLabel)).Payload);
global::System.Console.WriteLine((ReadSeat("AC")).Payload);
global::System.Console.WriteLine((ReadSeat(7)).Payload);
