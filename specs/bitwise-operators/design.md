# Bitwise operators design

The standard pipeline keeps the grammar, resolved operator choice, finished-model checks and C# spelling separate. Packed structs and packed enums are outside this piece.

## Representation and binding

The grammar adds shift, bitwise-and, exclusive-or and bitwise-or levels between addition and comparisons. `^` remains a prefix from-end operator as well as an infix exclusive-or. Shift brackets remain individual tokens so nested generic arguments still close independently. The binder requires adjacent bracket spans for shifts.

`BinaryExpression` and `UnaryExpression` retain the new operator kinds. `BitwiseOperators` defines integral widths and fixed-width constant evaluation. `OperatorAdmissibility` refuses every nonintegral operand, including enums, before declared operators or enum conversions can intervene. The operator analyzer reports those refusals and supplies the `packed` remedy for enum operands.

`BitwiseOperands` contextualizes a fitting constant against the opposite operand. A complement is contextualized through its input, then computed at that width; this makes `b &= ~4` clear only one byte bit. A standalone constant complement can also take its assignment target's integral type. Shifts keep the left operand's unrefined type.

## Proofs and emission

Shift counts are obligations in the existing Stage 5 refinement flow, including the long form of compound assignment. They use the ordinary refinement diagnostics. The common fact reader folds exact operations, derives a nonnegative upper bound from either operand of `&`, and derives the reduced bound for a nonnegative right shift by a constant. Other nonconstant bitwise operations promise only their result type.

The emitter writes explicit operand and result casts inside unchecked parentheses. This preserves Mist's precedence, signedness and narrow widths independently of C# promotions. Compound assignment reuses its existing location and evaluation-order handling, converting a proved shift count to C#'s count type.

Exact patterns bind to the existing equality comparison pattern and use its comparability, coverage and emission rules. An explicit-equality marker retains their constant-bound obligation even when the scrutinee is generic, unknown or a union. Refinement declarations refuse the new exact-pattern syntax. A catch-all is exempt from accumulated coverage, but an earlier catch-all still refuses it. The backend uses a runtime true guard before a later fallback so C# does not reject the deliberately retained arm.

## Choices made while building

- Whole numbers include the eight fixed-width integer types and `char`, consistent with the refinement interval domain. Character binary promotion follows `+`; complement and shifts preserve `char`.
- The result of a transformation drops its operand's refinement. Its new facts belong to the shared refinement engine.
- Unparenthesized pattern bounds stop before `|`; a value expression containing `|` is parenthesized. This preserves the union separator in `int >= 0 | string`.
- Two fitting constants first try the left operand's type, matching left-to-right operator binding. Wider mixed operands otherwise follow addition's result type.
- A guarded catch-all does not cover later arms, as with existing guarded arms. An unguarded catch-all still does.

## Verification

Tier 1 checks cover widths, truncation, signed shifts, unsigned constants, operand admission and refusal, precise range decisions and fallback reachability. Tier 2 checks construct bodies directly to prove shift-count obligations and result ranges. The `BitwiseOperators` sample is composed into the existing Tier 6 orchestrator; it supplies the source-to-runtime regression coverage. Book snippets are emitted by SnippetEmitter. Run evidence belongs to Carbonek rather than this document.
