# SdkSandbox

A development project for working on the SDK. It references the package from disk (`file:../../com.marcusvieira88.gamesdk` in `Packages/manifest.json`, which is also listed under `testables`), so edits to the package recompile immediately.

* Scene: `Assets/Samples/Game SDK (in-game ads)/0.1.0/Basic Integration/BasicIntegration.unity`, an imported copy of the package sample. Re-import it from Package Manager after you change the sample.
* Tests: *Window > General > Test Runner*. EditMode runs the unit tests; PlayMode runs the end-to-end test (start the API first).
