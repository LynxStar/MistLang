# Supplied code

## Responsibilities

* `TreeBuilder.Supplied.cs` maps selected external signatures to the CLR operations that implement them, including projection through an intrinsic clone.
* `Supplied*` manifests and Mist sources isolate execution probes outside the test suite.
* `TreeBuilder.Exchanges.cs` supplies atomic operations for closed value layouts outside the CLR generic operation's supported set and enum comparison through object storage.
* `BodyLowering.Collections.cs` sequences calls that exchange ownership with target collection storage. It reuses the release and loop builders.
