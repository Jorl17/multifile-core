# Rules for changes

- Write no code about movies, series or episodes, and no `#if` for one app. Put
  the difference in a small class of each app, as listed in the README.
- Use only the language version and the APIs of .NET 6.
- Write types in full after `new`, because the analyzers of the two apps require
  different spacing for `new()`.
- Make the change here and run the Multifile tests of both apps. Then set the
  submodule of both apps to the same commit.
- Show that a test for a fault fails before the fix.
- Never weaken a check that protects a kept file.

For a long random test, set `MULTIFILE_TEST_SEEDS` and `MULTIFILE_TEST_STEPS` and
run `RandomSequenceFixture`. Add every seed that finds a fault to its test cases.
