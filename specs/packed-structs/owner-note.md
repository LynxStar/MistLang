# Mist: Packed Structs and Bitfields

**Design discussion:** December 23, 2026  
**Status:** Design exploration; syntax and implementation are not decided.

## 1. Motivation: C# flags interoperability

The immediate problem was importing a C# enum annotated with `[Flags]`. Mist's existing enum model does not naturally express combinations of flags, and Mist does not currently expose the necessary bitwise operators. We introduced a temporary workaround in the domain model, but that is not the desired language-level solution.

A conventional Mist enum describes a closed collection of distinct values. A flags enum, by contrast, describes independent Boolean dimensions of a single value. If there are 18 independently selectable Boolean flags, there are 2^18 (262,144) possible combinations, assuming no additional restrictions. A named combination is merely a constant of that type; unnamed combinations are equally legitimate.

For example, Read, Write, and Execute do not need to be cases of a discriminated choice. They are three fields of one value. ReadWrite is a convenient predefined value whose first two fields are true. A permission value with all three flags set is just as valid even if it has no predefined name.

The larger opportunity is to generalize beyond flags: a flags value is really a struct with compactly represented Boolean fields. We do not necessarily need a separate `flags` enum kind or even a separate `bitfield` kind. We need an ergonomic way to express compact storage, preserve named field access, and declare convenient predefined values.

## 2. Zig prior art

Zig's [packed struct](https://ziglang.org/documentation/0.15.2/#packed-struct) is particularly close to this idea. It provides ordinary struct field access over an explicitly defined bit representation. Fields occupy consecutive bit positions in the backing integer, beginning at the low end. Boolean fields need one bit; arbitrary-width integers, appropriately represented enums, nested packed structs, and packed unions can occupy other widths. An explicitly specified backing integer must match the total bit width. The backing integer determines the ABI representation; logical bit count is not necessarily identical to `@sizeOf` in bytes.

### 2.1 Boolean flags

Illustrative Zig code (based on the versioned language reference, not executed during this discussion):

```zig
const Permissions = packed struct(u8) {
    read: bool = false,
    write: bool = false,
    execute: bool = false,
    reserved: u5 = 0,

    pub const read_write: Permissions = .{
        .read = true,
        .write = true,
    };
};

var p: Permissions = .read_write;
p.execute = true;
const bits: u8 = @bitCast(p); // 0b00000111
```

The significant part is that ordinary struct construction, default values, field access, and constants already express what a flags enum was trying to achieve. The compact representation does not change the logical type into a numeric enum.

### 2.2 Mixed-width fields

Packed storage is not limited to Boolean flags. A single byte could contain one Boolean, a three-bit unsigned integer, and a four-bit enum:

```zig
const Mode = enum(u4) {
    idle = 0,
    active = 1,
    paused = 2,
};

const Status = packed struct(u8) {
    enabled: bool,
    priority: u3,
    mode: Mode,
};

const status: Status = .{
    .enabled = true,
    .priority = 5,
    .mode = .active,
};
```

Conceptually:

```text
bit   7 6 5 4 | 3 2 1 | 0
      mode    | priority | enabled
```

The field widths describe actual representation, while the fields retain their logical types. An enum field may have invalid raw bit patterns despite fitting in four bits; representability and validity are separate.

### 2.3 Why not pack every struct?

Zig's packed-field pointers may need extra information describing their bit location rather than acting as ordinary pointers to independently addressable data. Not every field type is permitted in a packed struct. Ordinary layouts give the compiler much more freedom to choose alignment and storage. See the [Zig struct and packed-field documentation](https://ziglang.org/documentation/0.15.2/#packed-struct).

The underlying tradeoff is important for Mist regardless of backend:

- Mainstream byte-addressed CPUs do not give each bit an independently addressable memory location. A physical load/store can operate on a byte or a larger word depending on the target and generated instructions.
- Reading a sub-byte value can need extraction; updating it can need a read-modify-write sequence to preserve neighboring fields. A compiler may optimize these operations, especially for whole-group writes.
- A normal reference to a Boolean field is not equivalent to a reference to a bit inside shared backing storage. A bit reference needs a containing address and a bit offset, or an accessor abstraction.
- Two threads updating different logical fields can still interfere if those writes target the same physical storage. Without synchronization, one update may overwrite the other. Packing alone neither supplies a lock nor makes updates atomic.
- A binary format or foreign ABI can benefit from explicit bit positions, but fixed layout gives up flexibility to change the physical representation without breaking that contract.
- Packing can improve cache density and throughput; it is not inherently slower. The tradeoff depends on whether data is read/written as a whole or independently, and on access frequency and contention.

### 2.4 Example of the shared-storage problem

Suppose two independently named Boolean fields share one byte:

```text
Initial storage: 00000000
Thread A reads:  00000000, prepares to set bit 0 -> 00000001
Thread B reads:  00000000, prepares to set bit 1 -> 00000010
Thread A writes: 00000001
Thread B writes: 00000010
```

The intended result was `00000011`, but A's update was lost. A single-threaded optimizer or an appropriate atomic update can avoid this example; merely naming the fields independently cannot.

Importantly, sharing a byte, a storage group, an atomic word, and a cache line are different concepts. We should not assume every packed bit requires reading eight bytes, or that putting fields in different bytes eliminates cache contention.

## 3. Direction for Mist

Arthur's preference during the discussion was to keep the normal struct model and make the packing limitation explicit up front. The key abstraction is not a special enum but a declared region of compact storage with a known size, e.g. two bytes of packed space that contain multiple logical fields.

The distinction is between a **logical field** and its **physical storage group**. A logical field may describe only a few bits; a storage group specifies which fields share a backing representation. The programmer should have a way to know that those fields are not independently addressable.

One possible shape (pseudocode, not existing or chosen Mist syntax):

```text
struct DeviceState {
    packed storage(2 bytes) {
        bool enabled;       // 1 bit
        bool ready;         // 1 bit
        uint<3 bits> mode;  // 3 bits
        uint<5 bits> count; // 5 bits
        reserved 6 bits;
    }

    int errorCount;         // ordinary independently represented field
}
```

This is meant to illustrate the storage model, not prescribe a keyword, a bit-width type expression, a nesting model, or direct access syntax. The entire example group occupies 16 logical bits with the indicated reserved region. The size and alignment of the enclosing struct remain separate concerns.

### 3.1 Why explicit storage groups are interesting

- A single struct could hold some densely encoded state and other ordinary fields. The programmer need not choose between packing everything and packing nothing.
- The backing width makes the representation and sharing boundary visible instead of being an incidental compiler optimization.
- Accessors could expose ordinary named values without exposing low-level masks to the user.
- Named presets can be ordinary typed constants and anonymous combinations ordinary struct values.
- Different storage backends can implement the same logical model. The current C# emitter might lower a 16-bit storage group into a `ushort` plus generated accessors; a later native backend could lower it more directly. Both must preserve the language's semantics.

### 3.2 Ownership, borrowing, and concurrency

This is where packed storage intersects Mist's existing ownership and lease model. If two logical fields occupy overlapping physical storage, treating them as independent mutable borrow locations is unsafe unless the compiler can guarantee suitable access semantics.

A conservative starting point for investigation would be to permit value reads and controlled field assignments, but treat an exclusive mutation lease of one packed field as covering the storage group. Ordinary references to individual sub-byte fields would not be allowed unless Mist defines a distinct accessor/borrow representation with appropriate semantics. A separately declared atomic storage group could introduce explicit atomic operations later; automatically claiming that every field assignment is atomic would be misleading.

This is a proposed direction, not a settled rule. It should be tested against Mist's actual ownership model, including disjoint field borrows, retained leases, and safe shared mutation.

## 4. Interoperability with C# flags

The ambient/import layer could project a C# `[Flags]` enum into a Mist compact value with named Boolean accessors and constants. Preserve the original enum's nominal foreign identity at the interop boundary, exact backing integer width, and original bit assignments. For signed backing types, preserve the bit pattern rather than treating the sign as a separate flag restriction.

Example: a foreign enum containing Read=1, Write=2, ReadWrite=3, Execute=8 maps to three independent named flags at offsets 0, 1, and 3. ReadWrite is a combination of the first two rather than a distinct payload field. Offset 2 and any other unnamed bits must be handled deliberately; C# can represent underlying values that are not explicitly named.

A major interop question is how to handle unknown/reserved bits, especially when receiving values from newer versions of a library. Preserving the original bits through an import/export round trip is generally desirable, but Mist still needs a clear rule for whether it accepts, rejects, or exposes those bits in native source.

This model does not require forcing native Mist enums to adopt all of C# enum semantics. Native Mist enum exhaustiveness can remain unchanged. Bitwise operations on integers are also a separate missing capability; ergonomic packed-field access shouldn't depend on users learning a set of new mask expressions.

## 5. Other useful prior art

These were considered, but Zig best matched the intended ordinary-struct model:

- [Nim set types](https://nim-lang.org/2.2.6/manual.html): finite collections of ordinal values, often represented compactly, with set operations.
- [Free Pascal sets](https://docs.freepascal.org/docs-html/prog/progsu161.html): sets over a finite ordinal domain, useful as another precedent for flag combinations.
- [Swift OptionSet](https://developer.apple.com/documentation/swift/optionset): typed combinations represented through an underlying raw value.
- [Rust bitflags](https://docs.rs/bitflags/latest/bitflags/): library-generated flag types with named combinations and a distinction between known and unknown bits.

These are particularly useful for ergonomics around combining and testing flags. Zig provides the stronger precedent for heterogeneous fields and explicit storage layout.

## 6. Questions for a later design pass

1. Should packing apply to selected groups in an ordinary struct, to a whole struct, or both?
2. Is the backing size always declared explicitly, or can it be inferred for layouts without ABI constraints?
3. What is the minimal width declaration mechanism? Should it use a dedicated representation modifier, arbitrary-width integers, or existing Mist refinement/type facilities? The allowed values and their physical width need not be the same concept.
4. How are field offsets, reserved gaps, signed fields, endianness, and alignment specified? How does the design separate the numeric representation from byte serialization?
5. Which logical types are eligible? How do enums, nested compact values, and fields with invalid bit representations behave?
6. Which access paths can produce references or borrows, and when must a lease cover an entire backing group?
7. How do compound updates, atomicity, and shared mutable state work? Can a whole-group update avoid repeated RMWs?
8. What operations and construction ergonomics make the common flags case pleasant without adding a new type kind?
9. How do imported C# flags preserve aliases, composites, unnamed bits, and round-trip identity?
10. What can the current C# backend implement faithfully, and what requires a future native Mist/Shift representation?

## 7. Suggested first validation slice (not yet authorized for implementation)

Begin with a small Boolean-only group and a mixed-width example. Validate construction, access, updates that preserve neighbors, named presets, boundary values, rejection of oversized layouts, and the exact expected raw representation. Then test foreign flags round trips including nonconsecutive bit positions, composite values, high bits, and unnamed bits. Add negative borrow tests before generalizing to shared mutation. No runtime rewrite or IL weaving should be required just to validate whether this language abstraction feels right.

**Takeaway:** A bitfield is a representation of ordinary logical fields, not necessarily another enum kind. Make compact storage and its access restrictions explicit. Use Zig as prior art, not as a mandate to reproduce every Zig feature.
