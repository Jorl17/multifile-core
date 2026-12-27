#!/bin/sh
# Print the test filter for one of three parts of our tests, which can run side by
# side. Part 3 contains every class that is not in the first two, so a new test
# class is always in a part.
#
#   test-parts.sh <1|2|3> [quick]
#
# With "quick", leave out the slowest tests: random sequences, crashes and full disks.
set -eu

first="RandomSequence ReplacementPolicy CopyList FlushOrder OwnerLocks Update"
second="Crash FileDeletion Database Recovery CopyChange DownloadFolder DownloadRemoval Replacement Editor ExtraFiles"

one_of() {
    filter=
    for class in "$@"; do filter="$filter|FullyQualifiedName~.${class}Fixture."; done
    echo "(${filter#|})"
}

none_of() {
    filter=
    for class in "$@"; do filter="$filter&FullyQualifiedName!~.${class}Fixture."; done
    echo "(${filter#&})"
}

case "$1" in
    1) part=$(one_of $first) ;;
    2) part=$(one_of $second) ;;
    3) part=$(none_of $first $second) ;;
    *) echo "unknown part: $1" >&2; exit 1 ;;
esac

quick=
if [ "${2:-}" = quick ]; then
    quick="&FullyQualifiedName!~should_never_lose&FullyQualifiedName!~should_not_lose_a_file_when&FullyQualifiedName!~ends_at_any_step&FullyQualifiedName!~FullDiskFixture"
fi

echo "FullyQualifiedName~Test.Multifile.$quick&$part"
