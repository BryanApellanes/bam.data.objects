# Bam.Data.Objects

## Type storage

Type instances properties are stored thusly:

A pointer to the properties value is stored in a dat file at the following location:

- {RootStorage}/{Name}/{Space}/{TypeName}/{Id}/{en}/{ti}/{fi}/{er}/{PropertyName}/{version}/dat 

The value itself is stored in a dat file at the following location:

- 

## Deleting values

Values are content-addressed, so two objects with the same value share one stored copy. An empty marker file per referring object, under `{RootStorage}/raw-refs/{segmented hash}/`, records who uses each value. Deleting an object releases its markers and deletes each value nothing else refers to (bam.data.objects#20).

Archived objects keep their values: archiving moves an object's markers to an owner named for its archive path. `IObjectDataArchivePurger.PurgeAsync<T>(match)` removes archived objects a predicate matches, for good. It releases their values the same way, so a value another live or archived object uses stays (bam.data.objects#24).

`{RootStorage}/raw-refs/complete` says every stored pointer has its marker. When it's missing, the next delete scans the store and adds the markers first.

**Operators:**

- If a build older than this one wrote to the store after `raw-refs/complete` was written, delete `raw-refs/complete` before this build deletes anything. Older builds save values without markers, so trusting `complete` would let a delete remove a value that an object an older build wrote still uses.
- When restoring a store, restore `objects`, `archive`, `raw` and `raw-refs` together from the same backup. After a partial restore, delete `raw-refs/complete` before the store is used.
