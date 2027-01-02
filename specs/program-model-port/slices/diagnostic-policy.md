# Diagnostic admission policy

The path starts at manifest and command line composition, then branches to analyzer selection
and severity at admission. The public C# records keep their constructors, defaults, equality,
deconstruction and copy syntax. Only the following projections cross into Mist. There are no
source out parameters or iterators, so no enumeration is materialized or needs timing.

| Form | Mist contract | Ownership, equality and failure | Evaluation and cost |
|---|---|---|---|
| DiagnosticPolicy record | `struct AdmissionSettings(bool all, IDiagnosticNumberSet promoted, IDiagnosticNumberSet disabled, IDiagnosticNumberSet enabled, string source)` | Get-only properties keep the projection immutable. The struct omits readonly because the CLR set interface cannot express Mist readonly calls. Borrows immutable sets and source for the merge. No projection comparison. Record equality continues to use set identity. | Stack values and short-lived wrappers, no element copies on projection. |
| DiagnosticPolicyOverrides record and policy copy | `AdmissionSettings WithOverrides(bool? all, IDiagnosticNumberSet? promoted, IDiagnosticNumberSet disabled, IDiagnosticNumberSet enabled, IDiagnosticNumberSet empty)` | Arguments live for one call. Absence inherits, except an explicit all flag clears an omitted list. An explicit list, including empty, wins. Either promotion input sets the source. | One new policy record. Each side unions its switches then excludes the opposite switches, so a conflict removes both. Same eager immutable operations and structural sharing, with one wrapper per result. |
| MistDiagnostic record and DiagnosticNumber record struct | `bool DiagnosticAdmission.IsEnabled(bool optional, bool enabledByDefault, string number, IDiagnosticPolicyLookup policy)` | Descriptor stays with its producer. The borrowed number string carries the entire value key. Membership uses the original set comparer. False skips the rule. | No allocation. Only optional rules probe a set, disabled for default-on and enabled for default-off. |
| SeverityPolicy named tuple | `AdmissionSeverity DiagnosticAdmission.Apply(bool fixedRule, int severity, int error, string number, IDiagnosticPolicyLookup policy)` | Readonly value result with effective enum value and optional reason. No comparison. No reason for fixed rules, existing errors or unpromoted findings. | Fixed and error short-circuit. One lookup otherwise. Named promotion precedes blanket promotion. Only promotion builds a reason string. |

No diagnostic, location or model entity is recreated. Set operations retain the manifest
comparers and propagate their exceptions. The CLI and manifest readers retain input validation.

## Bridge and proof

Under `Source/Mist/Common/Diagnostics`, `DiagnosticPolicy.cs` supplies membership by value,
`DiagnosticPolicyOverrides.cs` wraps original sets and constructs the public copy, and
`SeverityPolicy.cs` converts enum and tuple representations. These adapters and
`ProgramModel/Contracts/Diagnostics/IDiagnosticNumberSet.cs` and
`ProgramModel/Contracts/Diagnostics/IDiagnosticPolicyLookup.cs` retire when the diagnostic
types and their consumers can share native Mist representations.
`DiagnosticAdmission.ProgramModelSeed.cs` retires when bootstrap uses Mist directly.

`DiagnosticAdmissionTests` checks target provenance and policy edge cases alongside
`SeverityPolicyTests`, `OptionalRuleGateTests` and `DiagnosticPolicyOverridePrecedenceTests`.
Run on both targets with `ProgramModelTargetTests` for emitted access and failure anchors
and the full suite for compiler behavior.
