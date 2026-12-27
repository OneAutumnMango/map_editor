# CI/CD

Modelled on the MHR mods: a tag `X.Y.Z` tests, packages and publishes a GitHub release. Every push also tests and packages.

- The plugin compiles in CI against metadata-only stubs in `lib/` (chosen over a self-hosted runner or tests-only CI). Workflows point `GameManaged` and `ProfileDir` at them; the project files are unchanged.
- The tag must match the version strings in the source, because the version is compiled into the DLL.
- Thunderstore publishing is a separate job, disabled until the repository variable `THUNDERSTORE_PUBLISH` is `true`.

Limits: stubs can lag behind the installed game, so a green build does not prove the mod works with a newer game version. Nothing runs inside the game.
