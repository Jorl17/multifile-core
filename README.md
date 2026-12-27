# multifile-core

The code that radarr-multifile and sonarr-multifile share: the rules for adding,
replacing or refusing a video file, our own database tables, the replacement of
files with recovery after a crash, the list of copies that a person can edit, and
the check before a finished download is removed.

This is source code, not a library. Each app includes this repository as a git
submodule in `src/Multifile.Shared` and compiles the files into its own projects,
against its own `NzbDrone.*` types. It cannot be built alone. The address of the
submodule is relative, so the three repositories must belong to the same account.

- `Source/` is compiled into `NzbDrone.Core`.
- `Platform/Common/` is compiled into `NzbDrone.Common`, `Platform/Mono/` into
  `NzbDrone.Mono` and `Platform/Windows/` into `NzbDrone.Windows`. This is the
  code for links, file identities, folder moves and renames that never overwrite
  a file. The official disk code calls it.
- `Tests/` is compiled into `NzbDrone.Core.Test`.

An owner is what has one folder and one id: a movie or a series.

## What each app provides

In `NzbDrone.Core`:

- Global aliases: `AppStartupException`, `OwnerHistory`, `OwnerHistoryEventType`.
- `MultifileApp`: the official table of the owners, the app's own columns of
  `MultifileFiles`, the type handlers for them, and `CloneProfile`, which copies a
  quality profile.
- A part of `MultifileFile` with the properties for these columns.
- `ICopyFiles`: every video file with its items, and the title of an owner.
- `IDownloadOwners`: the files of an owner and the check for samples.
- `IVersionComparer`: the comparison of a new file with an existing one by the
  official rules of the app.
- A part of `QBittorrent` with `GrabCategory`, `ImportedCategory` and
  `SetCategory`. The official class must be `partial`.
- When an app needs more than the path and the size of a missing file, a part of
  `VanishedFile`.

In `NzbDrone.Core.Test`:

- Global aliases: `AppStartupException`, `Owner`, `OwnerVersion`,
  `OwnerHistoryEventType`, `FileImportMode`, `FileImportResult`,
  `FileImportResultType`.
- `TestVideoReader`, and parts of `MultifileTestApp`, `TestRelease`,
  `LibraryState` and `RandomSequence`.

## Run the tests

Run `docker/multifile/unit-tests.sh` in the repository of each app. The filters
for the parts of the tests are in `Tests/test-parts.sh`.

Some tests are skipped when something is missing. The script provides both of the
following things and fails when a test was skipped.

- A second file system. Set `MULTIFILE_TEST_SECOND_DISK` to a folder on one. Without
  the variable we use `/dev/shm`.
- A user that cannot read a locked folder. Root in a container can do that, unless
  the container runs with `--cap-drop DAC_OVERRIDE --cap-drop DAC_READ_SEARCH`.

## Licence

[GNU General Public License, version 3](LICENSE), as for the two apps.
