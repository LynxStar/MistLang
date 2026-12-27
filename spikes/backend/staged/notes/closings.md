# Staged closings

## Responsibility of new files

* `Storage/TupleStorage.cs` owns the CLR layout of a pack wider than seven elements, including the constructor nesting required by that layout.
