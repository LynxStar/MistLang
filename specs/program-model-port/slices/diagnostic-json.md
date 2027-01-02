# Slice: the JSON diagnostic document and its counts

**Path.** It starts at a finished `DiagnosticDocument`, which `DiagnosticOutput.Complete` builds. It ends at the last
field written to a `Utf8JsonWriter`. It also covers the counts and the visibility that text output, the exit policy and
the document share. Work item: MIST-4948, under MIST-1061. It serves requirements 9, 11 and 14 of
[the diagnostics spec](../../diagnostics/requirements.md).

The Mist sources are in `Source/Mist.ProgramModel/Common/Diagnostics`. Each has a seed twin of the same name in
`Source/Mist/Common/Diagnostics`, ending in `.ProgramModelSeed.cs`.

## Mapping

"Borrowed" means the helper keeps the reference for one call and never changes it. The path has no source `out`
parameter, no iterator method and no record copy. The C# code matched on records; Mist reads the same facts through
contracts, and a number or form says which record it is.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `DiagnosticJsonWriter.Serialize` | function over a record | `void DocumentProjection.Write(IJsonSink sink, IDocumentContent document)` | The sink and the document are borrowed. C# owns the stream and the writer | Not compared | Exceptions of the writer and of the readings pass through | Counts first, then one occurrence at a time. Nothing is collected before it is written |
| `WriteDiagnostic` | record properties | `void OccurrenceProjection.Write(IJsonSink sink, IOccurrenceContent occurrence, int minimum)` | Borrowed | Not compared | As above | The message is rendered when its field is reached. A position is written only when it has a slot and an argument |
| `WriteSlot`, `WriteIdentity` | record patterns, recursion | `void SlotProjection.Write(IJsonSink sink, ISlotContent? content)` | Borrowed | Kinds by number | A missing value writes nothing, so the writer refuses a property left without one | One reading per value, made when it is visited |
| `WriteLocation`, `WriteNullableLocation`, `WriteLines` | record patterns | `void LocationProjection.Write(IJsonSink sink, IPlace? location)` | Borrowed | Forms by number | A range outside its text fails when its lines are read | One reading per location. Lines are computed once |
| `WriteFrame` | record patterns | `void FrameProjection.Write(IJsonSink sink, IFrameContent frame)` | Borrowed | Forms by number | A missing frame writes an empty object | One reading per frame |
| `Token<T>(value)` | generic function | `string? JsonFields.Token(string? name)` | Value | Value | An absent name stays absent | Uses `JsonNamingPolicy.CamelCase`, as before |
| `DiagnosticCounts.From(diagnostics, minimum)` | loop over a lazy sequence | `class SeverityTally(int minimum)`: `void Add(int severity)`, `Admitted`, `Errors`, `Warnings`, `Info`, `Hidden` | The caller owns the tally for one count | Not compared. `DiagnosticCounts` stays a C# record with value equality | Exceptions of the sequence pass through | C# enumerates once, in order, and keeps nothing. One more object of 40 B |
| `DiagnosticCounts.IsVisible` | function | `bool SeverityTally.IsVisible(int severity, int minimum)` | Value | Severities by number | None | No allocation |

The public signatures of `DiagnosticJsonWriter`, `DiagnosticDocument`, `NativeDiagnostic` and `DiagnosticCounts` are
unchanged.

Kept as before:

- An error is always visible. Everything else is visible from the minimum up. A hidden occurrence is still written and
  still counted under its effective severity.
- Native entries are not counted, and their severity is written as the provider spelled it. An occurrence's provider
  severity is a Mist severity, so it is a lower-camel token.
- The operation of an invariant frame is written as it is, although its value is an enum token.
- `path` is left out when it is absent. Every other absent field is `null`.
- A quantity is written as its invariant digits, so 128 bits survive.

## The bridge

`IJsonSink` has one method for each JSON token. Its adapter calls the matching `Utf8JsonWriter` method, which
encodes, escapes and checks the structure. Both bridge ends stream, so no second document exists.

All paths are under `Source/Mist/Common/Diagnostics`.

| File | Role | Removed when |
|---|---|---|
| `JsonFields`, `SlotProjection`, `LocationProjection`, `FrameProjection`, `SeverityTally`, `OccurrenceProjection` and `DocumentProjection`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `DiagnosticJsonWriter.cs` | The public entry. It owns the stream and the writer | The CLI calls the Mist projection |
| `Utf8JsonSink.cs` | Passes each token to `Utf8JsonWriter` | Mist owns the writer, or calls it directly |
| `SlotContent.cs` | Reads one slot value, and formats a quantity's digits | `SlotValue` is Mist's |
| `PlaceContent.cs` | Reads one location | `Location` is Mist's |
| `FrameContent.cs` | Reads one frame | `Frame` is Mist's |
| `OccurrenceReading.cs` | Reads an occurrence and its provider code | `Diagnostic`, `MistDiagnostic` and `ProviderCode` are Mist's |
| `DocumentReading.cs` | Reads the document and its native entries | `DiagnosticDocument` and `NativeDiagnostic` are Mist's |
| `DiagnosticCounts` in `DiagnosticDocument.cs` | Enumerates the sequence and holds the result | `Diagnostic` is Mist's |

`SlotShape` and `SeverityRank` repeat the numbers of `SlotKind` and `DiagnosticSeverity`, because comparing a CLR enum
in Mist boxes it. A test holds the names together.

## Cost

Best of nine rounds of 1,000 calls after warm-up, in a Release harness over the Debug compiler assemblies, on an Apple
arm64 machine with .NET 10. "Before" is the original C# code in the same process.

| Operation | Before | Seed twin | Mist |
|---|---|---|---|
| Empty document | 0.8 us, 1,072 B | 1.0 us, 1,120 B | 1.0 us, 1,120 B |
| One occurrence with two slots | 3.2 us, 7,098 B | 4.1 us, 7,248 B | 4.1 us, 7,442 B |
| 100 such occurrences | 93 us, 262,136 B | 114 us, 272,106 B | 118 us, 291,313 B |
| Count 100 occurrences | 1.0 us, 96 B | 0.9 us, 136 B | 0.7 us, 136 B |

"Before" allocated 7,242 B and 276,540 B for the second and third rows beside the Mist assembly, because rendering the
message already runs there. The port itself adds about 150 B and 0.2 us for each occurrence. A document is written once per command.

## Proof

| Claim | Where |
|---|---|
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | `DiagnosticProjectionContractTests`, Tier 1 |
| Exact bytes of a document, each location and frame, nested slots, 128-bit digits, uneven slots and arguments, counts at each minimum | `DiagnosticProjectionContractTests`, Tier 1 |
| Callers are unchanged | `DiagnosticJsonWriterTests`, `DiagnosticJsonFramePayloadTests`, `DiagnosticJsonWideQuantityTests`, `ProducerValueTests` and `CommandOutputSeamTests`, unedited, on both builds |
| Programs and samples behave as before | The full suite on both builds |
