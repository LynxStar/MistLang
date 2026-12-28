# MIST-4672 manifest name validation

The manifest name alphabet had five implementations. One regex decided for four fields, three Unicode character filters found diagnostic evidence, and the C# project property validator had its own ASCII scan. One ASCII scan now gives all five readers distinct rejected characters in code-point order.

| Reader | How it uses the result |
| --- | --- |
| Project name | Reports the returned characters with MIST0054 and stops parsing. |
| Namespace root | Reports the returned characters with MIST0057 and stops parsing. |
| Reference key | Uses the presence of a rejection to report MIST0067 and stops parsing. The diagnostic names the key. |
| Package name | Reports the returned characters with MIST0084 and continues to the next package. |
| C# project property key | Uses the same character scan with its own strict ending rule and reports MIST0094. |

The four manifest fields still allow a single final LF after a nonempty valid name. A final LF remains in the reported list if the name is rejected. The callers still own their empty-name diagnostics, length limits, and diagnostic order. Namespace syntax under `[global_usings]` uses its own identifier grammar.

## Correction

Run `mist run spikes/architecture/programs/<Name> --quiet`. Each manifest needs no Mist source because the compiler rejects it before loading source files.

| Program | Before | After |
| --- | --- | --- |
| `ManifestProjectName` | Exit 1, MIST0054 with `contains invalid characters: .` | Exit 1, MIST0054 with `contains invalid characters: 'é'.` |
| `ManifestNamespaceRoot` | Exit 1, MIST0057 with `contains invalid characters: .` | Exit 1, MIST0057 with `contains invalid characters: 'é'.` |
| `ManifestPackageName` | Exit 1, MIST0084 with `contains invalid characters: .` | Exit 1, MIST0084 with `contains invalid characters: 'é'.` |

All three have empty stdout. The package probe emits MIST0087 for the next package on both revisions. The rejection list also reports supplementary characters as complete Unicode scalars.

## Tests and fields

A differential probe agreed with the old regex on 262,145 inputs. It checked the empty string and every UTF-16 code unit alone, after an ASCII letter, before a final LF, and between ASCII letters.

- Tier 1 adds 11 cases for the manifest alphabet, ordering, deduplication, and LF boundaries. The direct rule test owns the character cases shared by multiple fields.
- Removed three Tier 1 property-key cases and four unclassified package-name cases whose character coverage moved to the shared rule. Kept the field-specific diagnostic, length, and strict property-key LF coverage.
- No fields or settable properties were added. A source scan found no thread-static, thread-local, or async-local fields under `Source/Mist`.

## For the owner

No open questions.
