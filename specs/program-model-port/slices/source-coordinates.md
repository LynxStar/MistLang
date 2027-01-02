# Source coordinates

`SourceText.ToLinePositionSpan` projects a half-open range in one immutable string. The path has
no source `out`, iterator, or `with` expression. Its three public record structs stay in
`Mist.Core` so callers retain their constructors, deconstruction, equality and hashing.
The Mist library sits below Core and sees only their scalar data.

| C# form | Mist signature or representation | Ownership and equality | Failures and cost |
|---|---|---|---|
| `GetLineStarts()` | `static int[] SourceCoordinates.Index(string text)` | Borrows the original string. SourceText owns the returned array and reuses it by reference. | Starts with zero even for empty text. One lazy O(text length) scan, growable list and exact array of one integer per line. |
| `SourceSpan(Start, Length)` record struct | `static SourceCoordinateSpan? Project(int[] starts, int start, int end)` | Borrows the index read-only. Inputs are values from Start and exclusive End. | Projects start then end independently, including reversed ranges. A negative endpoint returns absent. SourceText translates absence to IndexOutOfRangeException. |
| `OffsetToLinePosition` and `LinePosition(Line, Column)` record struct | `static SourceCoordinate At(int[] starts, int offset)`, returning `new SourceCoordinate(int line, int column)` | Readonly value, copied by components. | Binary search for the last start at or before offset, O(log lines). Past EOF extends the last column. |
| `LinePositionSpan(Start, End)` record struct | `new SourceCoordinateSpan(SourceCoordinate start, SourceCoordinate end)` | Readonly value. Neither transport struct is compared or retained. | Two searches per span, no heap allocation after indexing. |

Count UTF-16 code units from one, including both halves of a surrogate pair. CR and LF each
end a line, except that CRLF ends one line after LF. The LF inside CRLF still belongs to the
preceding line. A final terminator starts an empty line at EOF. There is no iterator to
materialize. The list-to-array copy already belongs to the first scan.

## Bridge and proof

- Remove `Common/Source/SourceCoordinates.ProgramModelSeed.cs` when bootstrap builds the Mist
  library by default. The selected build excludes this file.
- `Common/Source/SourceText.cs` owns lazy publication and wraps the two returned values.
  Drop the exception translation when Mist can throw directly. Drop the conversion and transport structs when the library can construct the public
  records directly. Path, content hash, SourceIdentity and Storm location adaptation stay
  outside the slice.
- Exercise the scan and projection directly, then check cache reuse and assembly selection
  through SourceText. Run the existing span and overlapping-origin properties, the valid
  and invalid ProgramModelTargetTests and the full ledger on each build.
