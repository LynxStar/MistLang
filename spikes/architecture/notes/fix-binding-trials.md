# Binding trials

## Stated arguments

Two paths used to resolve a competing list against the live model. One
read it for each distinct slot pattern and one supplied the shared pack
fallback. Both now use `BindingAttempt`. Equal patterns share an attempt,
and packing changes the arguments while preserving the reading that
produced them. A list with no competing slot interpretation still binds
directly.

`PostfixBinder` supplies the selected overload to
`MethodGroupExpression.SettleStated`. `MethodGroupConversion` supplies
the match before it is mapped to the declaration used in the function
reference. Both reach one decision about which attempt to apply.
With no winner, a clean reading still suppresses the errors of the
others. Otherwise the shared diagnostic or the first candidate's
diagnostic survives, without publishing its records. Shared spread
diagnostics still precede spread validation.

## Correction

At `ee9e304c2`, [ValueSlot](../programs/ValueSlot/Program.mist) exited
1 with empty stdout and `MIST0160` at 8,38 for the private type
`Box.N`. The integer argument selects the value slot, so the type
reading has no use to record. The corrected program exits 0 and prints
`value` with empty stderr. The review's `ValueOnly` and `PublicType`
controls print `value` on both builds. Changing the call to
`Pick<Box.N>("x")` selects the type slot and still gives `MIST0160`
at 8,38.

Four Tier 2 cases check that selecting a value or a type against an
ordinary or pack overload publishes only the selected naming once.
No test was removed. No added field or settable property has a writer
outside initialization.

## For the owner

None.
