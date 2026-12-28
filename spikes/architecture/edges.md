| What | Where | How many | What would replace it |
|---|---|---|---|
| A second reading of the grammar can reject a sized allocation and accept a numeric namespace | `Parsing/MistParser*.cs`, `TypeArgumentRecovery.cs` | 4 independent recovery paths, 138 cases, 7 follow-ups on dependent arguments alone | Ask the grammar for the span and role of the construct, then diagnose it once |
| Lowering, validation and traversal each list the inputs of an operation | `B/Steps/BodyLowering.Closed.cs`, `B/Check/BodyShape.cs`, `B/Data/StepWalk.cs` | The same 15 operations with direct inputs in 3 functions | Describe each input with its role and order once |
| Special library calls are recognized again while making the C# tree | `B/Tree/TreeBuilder*.cs`, `B/Storage/DeferredStorage.cs` | 13 selections in 5 functions, revisiting regex and task names | Attach the required adaptation to the chosen signature |
| The backend changes the lifetime plan after asking analysis for it | `B/Facts/ProgramFacts.cs`, `B/Data/MemberBody.Accessors.cs` | 1 setter exception, 6 plan updates, 1 direct case | Describe a backing store before computing duties |
| Incoming and outgoing type names have separate owners | `E/AmbientProvider/WellKnownTypeMap.cs`, `E/ClrSpelling.cs` | 23 exact pairs repeated across tables of 60 and 30 rows | One list with explicit directions and delegate families |
| The manifest can reject a name and list no offending characters | `Driver/ProjectFileParser.cs` | 4 uses of the name pattern, 3 repeated character filters, 22 nearby cases | Derive acceptance and the explanation from the same character check |
| Consuming a diagnostic option requires a second list of command names | `CLI/Args`, `CLI/Program.cs` | 7 words in 4 places, 7 cases just for lookahead | One command description shared by both readers, help and dispatch |

# Edges and the new C# emitter

Read at `0afa3276c87148052655caf60382d25e0a147c84`. The strongest reason to change the parser is a wrong answer.
In the new emitter, one-offs are gathering around **what a step reads**, **which supplied calls need help**
and **who decides a setter's obligations**. The stage boundaries are useful. Keep them and move these answers to the point
where the necessary information first meets. The evidence for retiring tests is much narrower than the evidence for moving decisions.

## 1–2. Decision inventory and evidence

[edges.tsv](edges.tsv) contains the inventory. Read by `decision` key. Paths omit `.cs` and start in `Source/Mist`,
except `Diag` = `Source/Mist/Common/Diagnostics`, `CLI` = `Source/Mist.CLI`, `E` = `Source/Mist/Backends/CSharpTranspiler`,
`B` = `E/Staged`, `T` = `Test/Mist.Tests`, `CT` = `Test/Mist.CLI.Tests`. Commas in a line reference mark overloads.

- **decision** gives the answer, inputs, homes, mechanism, assigned cases and narrow changes found in history.
  G means one rule, traversal or authoritative table. L gives the length of a list of shapes or names. M mixes rules with specific cases.
  A plain data record travels with the decision that produces or reads it. Internal helpers appear with the answer they serve.
- **report** gives each issued code referenced at a producer, including host errors and the factory's own errors.
  There are 123 distinct codes in 124 groups of sites. `MIST0122` also carries the targeted dependent-argument explanation.
  The registry defines codes for other areas too. Their rule decisions belong to those areas.
- **test** gives class, method, path, declaration line, kind, declared tier and cases. Last column lists literal code or qualified
  descriptor mentions from the test attribute through the text before the next test, including any intervening helpers.
  The tiers and counts on **report** rows count those mentions, including negative assertions. They are a lookup aid.
  Indirect assertions can miss this search and a shared helper can give an incidental hit. Use **decision** for the primary grouping.
- **history** gives the quoted subject, commit and relevant touched paths. The final columns on decision and report rows
  count and list the identified changes. Section 3 explains the limits.

Storm and its generated parser are outside the review. `grammar` and `tokens` count the tests at that boundary separately.
Tests of binding, analysis, fixtures outside this area and the CLI placeholder are left to the other surveys in `other-*` rows,
including stampability, purity and lifetime cases physically under `T/Backend`.

### Reading the lists

| Decision | Evidence and scale | Interpretation |
|---|---|---|
| Lexing and syntax refusals | `Lexing/MistLexer:12`, `StormLexerDiagnostics:9` match source and error coordinates. `Parsing/ParserSyntaxRefusals:11` has 2 checks. `AccessModifierSyntax:8` recognizes 4 access words. `MistParser:195,210` scans for 2 retired identifiers. | Token identity and grammar choices are legitimate. The isolated word scans could share a pass. |
| Recovery | `MistParser:39–45,113–120,225–268,303–319,432–456` has 4 unconditional diagnostic scans after parsing, 3 split-list contexts, 15 primitive kinds and 23 exclusions. `MistParser.AbstractPropertyDefaults:106–137` makes 6 choices at member depth and recognizes 4 type starters at 251. | Each scan depends on the grammar continuing to have a particular shape. The 4 paths ranked above are size, qualified names, abstract properties and angle recovery. The retired words are separate. |
| Mist printing | `MistPrettyPrinter.Expressions:375`, `.Members:145`, `.Statements:30` etc. `rg '^ +case ' Source/Mist/Parsing/MistPrettyPrinter*.cs -c` gives 49 expression, 11 member, 37 statement, 35 declaration, 19 pattern, 24 type and 1 root labels. | These labels spell distinct productions. Count is for statement switches only. Preserving precedence, punctuation and source lexemes is the work. |
| Diagnostics | `DiagnosticHelper:15,27` handles 4 explicit origin paths and 4 span-bearing forms. `DiagnosticJsonWriter.Locations:11,26,81` has 6 named kinds plus fallback, 6 payload cases and 7 frame cases. `DiagnosticJsonWriter:128` has 11 slot cases, `LegacyArguments:40` 9 explicit kinds. | Distinguish the wire format from admission. Adding a location requires checking both JSON switches. Bounds already have one home. |
| Driver | `ProjectFileParser:24,525–555` has 6 managed properties and 3 policy keys. `NuGetRestoreFailure:87,101` names NU1301 and NU1101–1103. `TargetRuntime:8–36` selects explicit, host or derived runtime. | Tables here implement external formats or documented choices. Character validation is the exception. |
| CLI | `CliArgumentParser:49–134` has 9 option branches including 2 short aliases. `DiagnosticControls:38–48` has 6 control names, 3 policy flags and 7 command exceptions. `CliArguments:5` also has a no-command state. | The two option readers can disagree about which token belongs to whom. |
| Ambient projection | `MethodProjector:144–169` derives slot kind from accessor and method flags. `ClrReadonlyMembers:22–63` trusts exact signatures on 21 hosts (`rg -c '^ +new\(typeof' E/AmbientProvider/ClrReadonlyMembers.cs`, expanding E). | Keep positive evidence for readonly effects. A method name alone cannot tell whether it calls user code. |
| Declaration discovery | `CloseDeclarations:161–252,282–513` has 10 and 21 outer guards respectively (`sed -n` each range, `grep -c '^        if('`). `ClosingPath:78–88` considers 7 kinds of nested parts. `CloseDeclarations.Views:50` excludes static, ref and non-value parameters. | Following dependencies and testing for expanding recursion ask different questions. The latter also looks inside type packs. |
| Storage | `Representation:44–55` has 6 specific arms and a fallback. `ChooseType:356–420` has 12 outer tests from void through metadata spelling. `OptionalStorage:9` has 3 encodings. | A stored value, a public signature and a legal lifetime answer different questions. See below. |
| Tree | `TreeBuilder:340–415` has 56 non-fallback arms (count lines containing `=>` in that range). `TreeBuilder.Contracts:35` names 3 pairs to supply the non-generic enumerable and cursor surface. `SuppliedTypes:10–20` handles 2 exchange names and 3 reasons to bridge. | Most arms translate a decided operation. Selecting behavior by the original member name inside that translation is the exception. |
| Facts | `ProgramFacts:201–211,276–320,323–331` has 3 special readonly receiver arms, resolves native, qualified or ordinary targets, and maps input modes to 4 passing conventions. | Most answers come from analysis or the model. The setter plan below is different. |

### What crosses the emitter boundaries

`CloseDeclarations.From:30–114` starts at the entry and roots, drains pending signatures and follows the types and calls
that lowering reports. `BodyLowering:162–166` builds that report. A missed input there can keep a type out of storage even
if validation knows perfectly well how to check it. A view constructor also has to revisit already reached slots and field
initializers (`CloseDeclarations.Views:27–47`). That is a real dependency on reach order.

`ProgramFacts.Invocation/Resolve:263–320` takes the chosen implementation, closing and writer table. The no-writer path
looks up a qualified answer, including a getter or setter, then resolves the target. The writer path consults the slot
binding. Both use `FlowContent.Select` for ordinary dispatch. I found no reason to make a second overload resolver.
`ProgramFacts.Passing:344` delegates to `FlowContent.Passing`. `ProgramFacts.Settle:364` delegates to `LoweredReads`.

`Representation.Choose:106–181,212–262` distinguishes how a value is stored from what a signature promises.
For an optional reference, `OptionalStorage:21` exposes the nullable signature while carrying the reference itself.
`Representation.SharedDefinition:339–353` is a narrow exception worth keeping visible. It preserves an empty class's generic identity
only after excluding nested types, views, fields, members, signatures, contracts, constraints and unsuitable arguments.
`GenericStorageTests.OnlyAnEmptyClosingCanShareTheClrDefinition` and `Storage/ClosedMetadataTests` guard that boundary.
The more promising precedent is `Representation:235–253` deciding the exchange bridge and `TreeBuilder:42–46` consuming that decision.

## 3. History

I read subjects and changed paths at the survey revision, without consulting classic implementation.
For each decision I counted a change when the subject identifies a specific added case, exception or corrected boundary
on a relevant path. A commit can supply one such case to several decisions. I excluded undifferentiated landings,
formatting, tests alone, moves and merges. The counts are **lower bounds**. Zero means no attributable case identified.
A report row uses the narrower attribution to that refusal. Several old subjects predate current numbers.
The TSV lists the selections, including all examples where fewer than three surfaced.

```sh
rev=0afa3276c
S=Source/Mist
E=$S/Backends/CSharpTranspiler
B=$E/Staged
git log --format='%h %s' "$rev" -- "$S/Parsing/MistParser.cs" "$S/Parsing/TypeArgumentRecovery.cs"
git log --no-merges --format='%h %s' --name-only "$rev" -- "$S/Backends"
git log --no-merges --format='%h %s' "$rev" -- "$S/Driver" "$S/Common" "$S/Lexing" "$S/Parsing" Source/Mist.CLI Test/Mist.Tests/Helpers
```

- **Recovery.** After `7f5d7eaf1`, the MIST-2709 run adds 7 boundaries. Examples include `62973bf49` “Recover dependent slot diagnostics across comparison boundaries”, `1c5a8ea73` “Recover nested dependent slots across parameter types” and `13ceed41f` “Recover dependent slots across expression lists”. See `angles` for the complete run. The `abstract` follow-ups cover tuple types and attribute arguments. `8ea70380b` adds function elements to `size`.
- **New emitter.** `56b43746d` “Compile regex literals and share full-match boundaries with literal predicates”, `ef5a8cd83` “Project query lambdas, intrinsic clones, primitive bodies and closed CLR storage into staged calls”, `efb57f97e` “Fix staged call resolution, storage and invariant text emission exposed by the trial switch” and `0ee2aa6f4` “MIST-4636 Match observable defaults, replacement releases and text conversions in staged emission” all touch special handling. The last also touches the setter plan. Several changes share a commit.
- **Counterexamples.** The discovery sequence `76a8140ad`, `9bdfe2d87`, `1f79de57c` moves from stopping expansion to sharing equivalent recursive calls and comparing underlying arguments. The bounds sequence `de9c14cc1`, `f6650bfdd`, `3d74534fe` ends with related locations reusing the same check. Follow-ups can reduce duplication.
- **Driver.** The build-reuse follow-ups `ef134eb56`, `e6fbd3b75`, `76159f960` cover environment paths, unreadable SDK files and steering variables. Each restricts reuse where inputs are uncertain. The CLI launch fixes `a6a8b68bb`, `eaa4ae41b`, `ab977b054` cover spaces twice and then expected launch failures. The decisions and exact subjects are in `reuse` and `launch`.

## 4. What the cases guard

I counted source declarations in the assigned directories at the pinned revision. There are **4,429 cases**, including **1,015 with no tier**.
Of these, 701 belong to other surveys and 634 primarily exercise grammar or token choices delegated to Storm (465 and 169).
That leaves **3,094 cases for about 130 tested decisions** here. This estimate counts each populated handwritten decision row once.
An answer such as “which package files are used?” can produce several diagnostics. Counting a new decision for every refusal or
token spelling would obscure that. Conversely, a broad group such as declaration printing contains several obligations.
The 4 unpopulated rows (`qualified`, `operands`, `bridge`, `fixture`) mean no primary assignment in these paths. Indirect coverage is possible.

| Scope | Tier 1 | 2 | 3 | 4 | 5 | 6 | Unclassified | Cases |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Assigned paths | 1,693 | 1,181 | 432 | 99 | 8 | 1 | 1,015 | 4,429 |
| After moving `other-*` aside | 1,570 | 1,011 | 294 | 79 | 8 | 1 | 765 | 3,728 |
| Handwritten decisions | 1,444 | 951 | 253 | 65 | 8 | 1 | 372 | 3,094 |

Largest primary groups, with examples of shape repetition. See the TSV for every class, individual count and tier.

| Key | Cases | What varies |
|---|---:|---|
| grammar, tokens | 465, 169 | Many grammar and token choices. `FunctionTypeSuffixParseTests:11–23` varies the site of one array suffix 12 ways. These totals are boundary counts only. |
| bounds | 127 | **Repeated shape.** `FactoryLocationBoundsTests` and `FactoryRelatedLocationBoundsTests` each use 42 invalid and 16 valid rows. Both paths call `DiagnosticHelper.Place`. Keep the multiple-fault, existing-fault and related-location behavior. |
| attributes | 97 | **Repeated shape with real failure boundaries.** `AttributeProjectorMetadataFailureTests.MetadataFailureOmitsOnlyTheFailingAttribute` has 50 cases. Member vs parameter, 5 read sites, 5 failures. The separate tests for unexpected exceptions make a different promise. |
| alias | 88 | **Repeated lookup.** `AmbientTypeProviderV2AliasTests` runs the same 19 pairs through two lookups. `DelegateFamilyProjectionV2Tests` tries 17 arities each for Func and Action. Keep the different family rules. |
| angles | 76 | **Repeated site and spelling.** 47 Tier 2 in `TypeArgumentDiagnosticTests`, including 3 sites by 5 expressions at lines 17–33. Another 29 declared Tier 1 in `TypeArgumentRecoveryDecisionTests`. Keeping a comparison is a different obligation from refusing an expression. |
| catalog | 68 | Schema, uniqueness, category, validity and text stability differ. The 51 cases in `RegistryValidationTests` are poor candidates for a single happy-path check. |
| printexpr, printdecl, printtype, printstmt, printmist | 71, 109, 98, 66, 20 | 364 printing cases together. **Repeated spelling** includes 14 operator symbols in `PrinterArmRoundTripTests:14–28`. Its helper at 88–103 parses both original and printed input for each of the class's 51 rows. |
| readonly | 61 | `ClrReadonlyMemberTests` includes 16 exact-signature and 15 mutation exclusions. Those entries are the trusted facts. |
| command, controls | 60, 55 | **Repeated vocabulary** for 7 lookahead rows. Promotion precedence, missing values, output policy and errors are different decisions. |
| tuple, location, reuse | 58, 58, 56 | Nested tuple names, missing origins and changing build inputs have different consequences. No blanket reduction. |

The backend check tests are especially easy to miscount. `BodyCheckTests` and `BodyCheckStepKindTests` have 59 Tier 1 cases
across defined-before-use (12), settled operands (9), release exactly once (26), closed types (7), structured exits (4)
and the combined failure message (1). The five rules are named at `B/Data/BodyFinding:3–10`.
A test that a wait cannot skip cleanup is valuable even when the wait's input is already covered elsewhere.

**Tier caveat.** I counted metadata as written. `T/Parsing/ParenthesizedElementTypeParsingTests:7–25` declares Tier 1 and
calls the generated parser. `TypeArgumentRecoveryDecisionTests:30–31,69–70` passes constructed tokens, but
`TypeArgumentRecovery:226,245–246,259,401` runs parser entry points inside the decision.
These deserve tier review under the root rules. A Tier 1 count here does not certify isolation.

### Reproducing the totals

Use the TSV as the explicit assignment list. Sum only test rows for cases. Mixed parse/print classes are grouped by the main assertion, with explicit print-back and round-trip checks credited to printing. A fact or FsCheck property counts once,
a theory once per supplied row. This measures declared cases, excluding generated draws, helper loops and rediscovery effects.
No build, discovery or test execution was used.

```sh
F=spikes/architecture/edges.tsv
awk -F '\t' '$1=="test"{n[$2]+=$7;t[$6]+=$7;all+=$7}
 END{for(k in n)print n[k],k;for(k in t)print t[k],"tier",k;print all,"total"}' "$F" | sort -rn
awk -F '\t' '$1=="test" && $2!~/^(other-|grammar$|tokens$)/{n[$6]+=$7;d[$2]=1}
 END{for(k in n)print k,n[k];print length(d),"decisions"}' "$F"
awk -F '\t' '$1=="report"{split($3,a," ");c[a[1]]=1;n++}END{print n,length(c)}' "$F"
awk -F '\t' '$1=="history"{n[$2]++;print $2,$4,$3}END{for(k in n)print k,n[k]}' "$F"
T=Test/Mist.Tests
git ls-files "$T"/{Driver,Common,Parsing,Lexing,Backend,Integration,Helpers} Test/Mist.CLI.Tests |
  grep '\.cs$' | xargs rg --no-filename -o '^ +\[(Fact|Theory|Property|InlineData|MemberData)\b' | sort | uniq -c
```

The source check gives 1,768 facts, 157 properties, 538 theory methods, 2,189 inline rows and 15 member-data uses.
The latter supply 315 rows. The list by provider is `AliasEntries` 19 twice, `MetadataFailures` 50,
`FuncArities` 17, `ActionArities` 17, `Keys` 7, `InvalidLocations` 42 twice, `ValidLocations` 16 twice,
`MalformedArguments` 18, `WellFormedArguments` 6, `Combinations` 28, `CaseDescriptors` 7 and `Refusals` 11.
See the corresponding `MemberData` attributes for the lists and loops. Tier comes from class or method `Trait("Tier", "N")` only.

## 5. State passed between steps

| State | Writer and reader | Consequence |
|---|---|---|
| Parse positions and origin annotations | `MistParser:25,51–60,94–99,113–126`, `TypeArgumentRecovery:226–227,401–402` | The caller reads last and farthest positions after the parse. Trial parses also produce positions. Possible angle spans and split-list end travel on an operand's origin beside its source. Capture the positions with each result. |
| Standard trees | `StdlibParseCache:13–39`, `CompilerDriver:372–500` | First complete offer wins process-wide. Lookup compares only unit count, although the driver accepts injected lexers and parsers. Equal counts do not prove identical units or producers. I found a dependency on stable inputs. I did not observe a stale result. |
| Diagnostic stage, policy, ordinals | `DiagnosticBag:28–41,113–128`, `DiagnosticOperation:5–17`, `ProjectFileParser:88–96`, `DiagnosticOwnership:8–22,72–75` | Each producer sets Stage, the root sets policy, admission numbers once, withholding swaps lists in a finally scope and replay restores the enclosing cursor. Sharing the operation makes suppression of duplicate deliveries possible. |
| Result order and output | `ResolutionDiagnostics:17–30`, `CompilerDriver:95–121`, `DiagnosticOutput:17–23,29–88` | Earlier delivery can precede restore. The saved insertion point and ordinal sets reconcile the final result. Completion closes the JSON document, so late host failure goes to text. |
| Build context | `BuildChain:13–21,43–60`, `BuildSurroundings:14–43,62–95`, `SdkReferencePathCacheFile:17–27`, `PackageRestoreCache:24–36` | An environment variable passes the ancestor manifests between builds. Disk caches outlive a command. Reuse depends on the captured surroundings and validated files. |
| Ambient type population | `AmbientTypeProviderV2:18,68–104,168–204` | Registration attaches target storage and CLR names to declarations and retains a resolver. Later projection sees that populated model. The tables below partly duplicate its inputs. |
| Discovery and duties | `CloseDeclarations:20–28,78–111`, `CloseDeclarations.Views:30–44`, `ProgramFacts:44–79` | The queue, reached sets and instantiated-view flag are local to a discovery. The plan mutation crosses an analysis boundary. |
| Per-body and tree state | `BodyLowering.Releases:10–18`, `BodyLowering.Packs:12–16`, `TreeBuilder:22–63`, `TreeBuilder.Text:15,42–62`, `TreeBuilder.Regex:11,45–58`, `TreeBuilder.Contexts:11–31` | Local bindings and gates survive until later steps. Building a member registers helpers, then Build inspects the collected maps. Invariant formatting emits a save and restore of the caller's culture. The latter happens in the compiled program. |
| Test fixtures | `T/Helpers/StdlibTestHelper:31–69`, `ProgramModelProbe:33–51,145–217`, `VariadicsCompilerFixture:13–28`, `RuntimeBoundaryTasks:5–41` | A lazy library shares parsed trees. The model probe owns scratch output and parses source. The variadics fixture holds a lexer and parser. Readiness and cleanup use explicit task inputs. Hand-built fragments supply data to their owning areas. |

No thread-static field found by `rg 'ThreadStatic|AsyncLocal' Source/Mist/{Backends,Common,Driver,Lexing,Parsing} Source/Mist.CLI Test/Mist.Tests/Helpers`.
The AsyncLocal hit at `TreeBuilder.Contexts:23` constructs a C# type for emitted code.

## 6. Wrong answers encountered while reading

These are source traces of the named stage. I did not execute the examples or infer downstream diagnostics from them.

**A bracketed size is present.**

```mist
var x = stackalloc A<int>.B[1];
```

`Grammar/Mist.storm:473,741,777` permits a nested name after type arguments.
`MistParser:39,251–265` stops just after the first closing angle. The next token is the dot.
Lines 161–168 and 186 unconditionally report **MIST0124** at `stackalloc`.
The parser needs no declarations for A or B to make this mistake. The converse also occurs.

```mist
var x = stackalloc (int, int)[];
```

The tuple is an element type at `Mist.storm:475,479`. `SkipElementType:225–269` has no opening-parenthesis path.
`MistParser:154–159` skips the size finding, so the dedicated **MIST0124** is absent even though the brackets are empty.
The requirement for a size-specific error is in `specs/stack-only-types/requirements.md:83–86`. A generic parse error can remain.

**A numeric segment passes the handwritten name check.**

```mist
namespace 42;
```

`Grammar/tokens/literals.storm:13` makes 42 an integer. `MistParser:15,335–379,399–429,432–456`
treats every kind outside the 23 exclusions as a possible keyword. The rewrite keeps the channel and lexeme but
gives 42 the identifier kind. The stream passed to the parser therefore satisfies `QualifiedIdentifier` and the file-scoped
namespace rule at `Mist.storm:21,33`. Hidden whitespace remains hidden. The original tokens returned at `MistParser:72–76`
still say integer.

**A manifest error loses its evidence.** This one needs only `mist.toml`, with `name = "Caf\u00e9"`.
The ASCII pattern at `ProjectFileParser:34–35` rejects the final letter. The filter at 114–119 accepts Unicode letters
and removes it from the offending list. **MIST0054** gets an empty sequence, rendered as empty text at
`DiagnosticRenderer:62`. The namespace-root and package copies at 138–145 and 305–312 have the same mismatch.
The property-key tests already use this input at `T/Driver/CsprojPropertyKeyValidationTests:12`.

## 7. Ranked changes

Order reflects wrong answers avoided and duplicated decisions retired. Counts refer to existing responsibilities touched. Most files would remain. Case counts give the affected groups and, where justified, a smaller set to replace.
Task estimates describe separable changes, with their tests. They are sizing estimates only.

### 1. Get recovery boundaries from the grammar

Have the grammar return the consumed span even for a recognized bad form. For `A<int>.B[1]`, inspect the size after
the whole element type. For an empty size, recognize a recovery form with an error and no successful allocation node.
Accept a keyword in a name segment only when it is positively identified as a keyword. For abstract members, inspect
the parsed accessor or a recovery node for its body. The current scan tracks whether an attribute had arguments,
then treats `this` specially (`MistParser.AbstractPropertyDefaults:106–124`).

Keep ordinary comparisons intact. For `Use<n + 1>(2)`, carry the candidate span and enclosing role from the grammar,
then let the existing resolution of ambiguity decide whether to offer the naming diagnostic.
Today `TypeArgumentRecovery:219–263,330–369,519–544` substitutes a brace for the angle, tries a repaired expression
list, replaces expressions with zero and tries larger productions. The parameter tail alone recognizes 4 continuations
(with, where, constructor chain, indexer body). The split-list logic separately knows arguments, arrays and tuples.

- **Reach.** 3 files. Target the 4 size functions in `size`, 2 in `qualified`, 8 abstract scanning functions
  (`rg -n '^    private static' Source/Mist/Parsing/MistParser.AbstractPropertyDefaults.cs`, excluding the reporting helper),
  and 6 context-repair functions in `TypeArgumentRecovery` at 237, 264, 299, 330, 378 and 406. That is 20 functions to simplify or retire.
- **Tests.** 26 size, 36 abstract, 76 angle, 0 dedicated qualified-name cases. Replace the 16-row primitive/unknown theory
  in `ParserTokenScanTests` with a check per genuinely different boundary. Keep mixed valid and invalid constructs,
  comparison silence, nested slots and recovery before a later error. The angle cases cannot all collapse into one.
- **Risk and size.** Backtracking can change error position, suppress later diagnostics or slow valid code.
  Restructuring plus restoring the grammar and existing size contract. Allow 5 tasks for element extent, name segments,
  abstract members, angle candidates and removal of trial repairs. No language decision for the traced cases.

### 2. Give every lowered input a role once

`StepWalk.DirectOperands:161–177`, `BodyLowering.Closed.CheckClosed:89–210` and `BodyShape.Operation:139–244`
all enumerate **Copy, Read, UnaryOperation, BinaryOperation, Call, Attempt, Invoke, GetProperty, Construct,
Convert, Clone, Test, AllocateArray, RangeOffset and ArrayLength**. Those are the 15 operations with direct inputs.
StorageDefault has none. MakeFunction and Start introduce a separate body. The three switches have 16 non-fallback arms,
16 case labels and 18 case labels respectively, counting grouped patterns once.

For a Call, yield the receiver as holder, then each argument in order with its passing mode. Expose the target and
closed type arguments separately. Discovery can visit the types while validation checks whether each use needs a location.
Preserve the order of receiver, target and arguments. The current simple list loses the roles and the target.
`BodyPaths.Index:291` already uses it, and `StepWalk.WalkParts:205` already distinguishes holder and value.

The slice change `2fd1cd4f7` illustrates the cost. Run the following with the paths from section 3.
Each path returns that same commit for `RangeOffset`. This shows coordinated edits. I found no missed input here.

```sh
for file in "$B/Steps/BodyLowering.Closed.cs" "$B/Check/BodyShape.cs" "$B/Data/StepWalk.cs"
do
  git log --no-merges --format='%h %s' -G 'RangeOffset' "$rev" -- "$file"
done
```

- **Reach.** 3 functions in 3 files become one description plus consumers. Keep path analysis and the independent rejection of unknown operations.
- **Tests.** No group dedicated to the shared enumeration. The 3 rows of `BodyCheckStepKindTests.TheNewOperandPositionsTakeSettledOperands`
  are the nearest shape checks among 9 settled-operand cases. Move role coverage down. Retire 0 path checks on this evidence.
- **Risk and size.** Flattening nested functions would leak captures into the caller. Reordering reads could alter discovery order.
  Restructuring only, 3 tasks for the description, discovery and validation.

### 3. Decide special calls when the target is known

Count selection sites, grouping alternatives in one arm. `TreeBuilder.OperationValue:361–374` has 3 call exceptions
(Type.Of, universal text/hash, regex). `TreeBuilder.Supplied.InvokeMember:31–46` adds 3 (primitive clone, task combiners,
external ToString). `TreeBuilder.Text.StandardCall:24–33` adds 4 (case conversion, integer conversion, console, sort).
`TreeBuilder.Regex.RegexCall:37–41` tests the 2 names again. `DeferredStorage.Combine:16` singles out WhenAny again.
That is 13 selections across 5 functions in 5 files. Also watch the 4 regex type checks at `TreeBuilder:347,374,375,406`,
one already included above. The property branch accepts any receiver property of that owner.

For a selected standard `IsFullMatch`, record “match the entire input” on the call target. The tree builder can apply
`Anchored` once without recognizing either method spelling. Use the existing exchange-bridge arrangement as precedent.
Include the declaration identity, assembly, signature and any required storage facts. Keep ordinary user calls ordinary.
A global dictionary keyed only by method name would lose the distinction.

- **Tests.** The `special` group has 2 cases. `ValueDisplayTests:33` inspects restoration of culture and
  `CultureInvariantEmissionTests` exercises program behavior. Neither enumerates the dispatch choices. Retire 0.
- **Risk and size.** Keep task result unwrapping, evaluation count, nullability and culture restoration even on exceptions.
  Restructuring only, 3 tasks for classification, regex/task consumption and text/primitive consumption.

### 4. Have analysis account for backing writes

`MemberBody.Accessors:18–21,81–92` synthesizes a write when an automatic setter must replace owned storage.
`ProgramFacts.Read:45–52` computes a lifetime plan, then `SetterStorage:56–79` walks assignments to that property,
skips coalescing and recognizes the setter input by local identity. It calls Replace, RecordConstruction, Cover, Follow,
Owe and Mark. This is a language-level ownership decision inside the emitter.

For the optional owned value in `StorageDutyTests:20–42`, give the lifetime planner the backing location, input
and closed property type. Its ordinary store transfer should then explain both replacement of the old value and
handoff of the input. Preserve the synthetic body as an emission concern.

- **Reach.** 3 functions in 2 files (Accessor, Read and SetterStorage). Retire the post-plan walk. Move the 1 Tier 2
  setter case to the transfer decision. Leave the unrelated static-initializer cases in place.
- **Risk and size.** A copied input, conditional write or skipped initialization can have a different duty.
  Preserve current behavior, including the coalescing exclusion. 2 tasks for planner input and consumer removal.
  Any change to which writes transfer ownership would require a language decision.

### 5. Declare CLR identities once, including direction

`WellKnownTypeMap.Entries:8` has 60 inbound pairs. `ClrSpelling.ByMistName:8` has 30 outbound pairs.
Count exact matches by joining each namespace to its name with a dot, and comparing in the same direction.
Of the outbound entries, all except Console, Convert, Func, List, Math, Regex and Type have exact counterparts.
That leaves **23**. The inbound table also spells out 17 Func and 17 Action arities.

```python
from pathlib import Path
import re
e = Path("Source/Mist/Backends/CSharpTranspiler")
outbound = set(re.findall(r'\["(.*?)"\] = "(.*?)"', (e/"ClrSpelling.cs").read_text()))
rows = re.findall(r'\[\("(.*?)", "(.*?)"\)\] = \("(.*?)", "(.*?)"\)', (e/"AmbientProvider/WellKnownTypeMap.cs").read_text())
inbound = {(m+"."+n, s+"."+t) for s,t,m,n in rows}
print(len(inbound), len(outbound), len(inbound & outbound))
```

Define Int32 once for both directions. Give Span an explicit erased length, generate delegate arities from their family rules,
and keep outbound-only entries explicit. `AmbientTypeProviderV2:142–204` already distinguishes registration of generic names.

- **Reach.** 2 table initializers and 2 lookup functions (ResolveWellKnownTypes and MetadataName), 3 files.
  Of 88 cases in `alias`, replace the 38 literal alias rows with shared consistency checks and independent witnesses.
  The 34 delegate arity rows could keep the two ends of each family and an interior example each. Retain checks of missing names.
- **Risk and size.** A naive reverse map would give the wrong arity or start projecting a type meant only for output.
  Restructuring only, 2 tasks for shared identities and family expansion.

### 6. Return invalid characters from the name rule

Use the same ASCII check to decide acceptance and collect offending characters. The project name, namespace root,
reference key and package name call `ValidNamePattern` at 112, 138, 186 and 305 of `ProjectFileParser`. Three then
recheck characters differently. `ValidateCsprojPropertyKey:475–492` already checks complete characters and returns
a sorted distinct list. For the manifest above, show the final letter once. Preserve field-specific limits, empty-name
errors and the difference between stopping at a bad project name and continuing past a bad package.

- **Reach.** 3 functions in 1 file (Parse, ValidNamePattern and ValidateCsprojPropertyKey).
  Of 22 `namecheck` cases, the 5 package-invalid rows and 5 property-invalid rows are the first to move to shared
  character checks. Keep field-level routing and the length boundaries.
- **Risk and size.** Avoid changing accepted names, especially separators and trailing newlines. One restructuring task
  for evidence on rejected names. Extending the accepted alphabet is an owner decision.

### 7. Share command vocabulary

`CliArgumentParser.ParseCore:152–192`, `DiagnosticControlParser.Parse` in `DiagnosticControls:48`,
`CliHelp.Write:16–22` and `Program.Dispatch:31–44` all know build, run, test, steering, inspect, restore and version.
For `--warnings-as-errors test`, the first pass must leave test in place. Give both passes a single command lookup
with positional roles and allowed modes. Let help and dispatch consume the same entries.
The version text is also written twice (`Program:37`, `DiagnosticOutput:79`). Share the value.

- **Reach.** 4 vocabulary functions in 4 files. Replace the 7 command-word rows of
  `DiagnosticControlParserDecisionTests:27` with a lookup consistency check and a representative token-boundary case.
  Keep the rest of `command` (60 including those rows), `controls` (55) and `help` (21) where they assert independent behavior.
- **Risk and size.** A project directory can look like a command. Keep the current precedence and missing-value behavior,
  including the distinct RID whitespace check at `CliArgumentParser:122–133`. Restructuring only, 2 tasks for lookup and consumers.

## 8. Leave these mechanisms alone

- **Admission and rendering.** `DiagnosticFactory:40–86` sends related and primary locations through the same bounds check.
  A bad span becomes absent and a breach names its producer. Test the range rule thoroughly once, then the routing.
  `DiagnosticBag:33–42` assigns one ordinal and severity, so replaying an admitted finding cannot promote it again.
- **Policy differences with evidence.** `ProjectFileParser:578–592` allows listing an already fixed error for promotion.
  `DiagnosticControls:104–113` rejects a fixed selector. `DiagnosticsPolicyTableTests.PromotingAnErrorDefaultIsAcceptedAndChangesNothing`
  and `DiagnosticControlMixedPromotionTests.PromotionListRejectsAFixedSelectorAfterAPromotableSelector` protect both.
  Sharing severity calculation is sound. Unifying accepted inputs needs an owner decision.
- **Test-framework warning.** The 4 suffixes and 2 package substrings in `TestFrameworkDetection:20–34` are exactly
  `specs/attributes-and-test-command/requirements.md:118`. A longer inference process would change the contract.
- **Runtime and tests.** `RuntimeAssetSelection:8–22` chooses the first available fallback per asset kind.
  `RuntimeBoundaryTasks:5,25` separates readiness from completion and preserves the original fault. Its 8 Tier 1 cases
  vary ordering and outcomes. Hand-built model and step helpers allow the emitter checks to avoid source parsing.
- **Emitter structure.** Keep the queue, explicit arguments, `ClosingComparison` choices, centralized wait facts,
  typed C# tree and file-local names. `WaitAnalysis:12–54` rewrites steps using supplied wait answers, and
  `FunctionStorage:15–32` derives a delegate from the parameter count, result and waits. This is the pattern to extend.
